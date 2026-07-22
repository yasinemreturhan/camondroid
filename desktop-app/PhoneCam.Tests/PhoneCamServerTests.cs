using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PhoneCam.Core;
using PhoneCam.Network;
using PhoneCam.Security;

namespace PhoneCam.Tests;

public sealed class PhoneCamServerTests
{
    [Fact]
    public async Task PairThenAuthenticateCompletesSecureHandshake()
    {
        using var certificate = CreateCertificate();
        var identity = new DesktopIdentity("computer-1", "Test PC", certificate);
        var devices = new InMemoryPairedDeviceStore();
        var offers = new PairingOfferManager();
        await using var server = new PhoneCamServer(identity, devices, offers);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await server.StartAsync(0, timeout.Token);
        var offer = offers.Create("127.0.0.1", server.Port, identity.CertificateSha256);

        string token;
        await using (var pairing = await ConnectAsync(server.Port, timeout.Token))
        {
            await pairing.WriteAsync(
                ProtocolFrame.Json(
                    ProtocolFrameType.PairRequest,
                    new PairRequest(1, offer.Nonce, offer.OneTimeSecret, "phone-1", "Test Phone")),
                timeout.Token);
            var ack = (await pairing.ReadAsync(timeout.Token)).Deserialize<PairAck>();
            token = ack.DeviceToken;
        }

        Assert.NotNull(devices.Find("phone-1"));
        await using var authenticated = await ConnectAsync(server.Port, timeout.Token);
        await authenticated.WriteAsync(
            ProtocolFrame.Json(
                ProtocolFrameType.AuthRequest,
                new AuthRequest(1, "phone-1", token, "Test Phone")),
            timeout.Token);
        var authAck = (await authenticated.ReadAsync(timeout.Token)).Deserialize<AuthAck>();

        Assert.True(authAck.Accepted);
        Assert.Equal("Test PC", authAck.ComputerName);
    }

    [Fact]
    public async Task SignalingAndMediaEventsFireThroughSessionInterfaces()
    {
        using var certificate = CreateCertificate();
        var identity = new DesktopIdentity("computer-1", "Test PC", certificate);
        var devices = new InMemoryPairedDeviceStore();
        var offers = new PairingOfferManager();
        await using var server = new PhoneCamServer(identity, devices, offers);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await server.StartAsync(0, timeout.Token);
        var offer = offers.Create("127.0.0.1", server.Port, identity.CertificateSha256);

        string token;
        await using (var pairing = await ConnectAsync(server.Port, timeout.Token))
        {
            await pairing.WriteAsync(
                ProtocolFrame.Json(
                    ProtocolFrameType.PairRequest,
                    new PairRequest(1, offer.Nonce, offer.OneTimeSecret, "phone-1", "Test Phone")),
                timeout.Token);
            token = (await pairing.ReadAsync(timeout.Token)).Deserialize<PairAck>().DeviceToken;
        }

        var sessionStarted = new TaskCompletionSource<ConnectedPhoneSession>();
        server.SessionStarted += session => sessionStarted.TrySetResult(session);

        await using var authenticated = await ConnectAsync(server.Port, timeout.Token);
        await authenticated.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-1", token, "Test Phone")),
            timeout.Token);
        Assert.True((await authenticated.ReadAsync(timeout.Token)).Deserialize<AuthAck>().Accepted);

        ISignalingTransport signaling = await sessionStarted.Task;
        IMediaTransport media = (ConnectedPhoneSession)signaling;
        Assert.Single(server.Sessions);

        var videoConfigured = new TaskCompletionSource<VideoConfig>();
        var videoNalReceived = new TaskCompletionSource<ProtocolFrame>();
        var audioPcmReceived = new TaskCompletionSource<ProtocolFrame>();
        var telemetryReceived = new TaskCompletionSource<DeviceTelemetry>();
        signaling.VideoConfigured += config => videoConfigured.TrySetResult(config);
        media.VideoNalReceived += frame => videoNalReceived.TrySetResult(frame);
        media.AudioPcmReceived += frame => audioPcmReceived.TrySetResult(frame);
        signaling.TelemetryReceived += telemetry => telemetryReceived.TrySetResult(telemetry);

        var controlReceived = new TaskCompletionSource<ProtocolFrame>();
        var relay = ForwardFramesAsync(authenticated, controlReceived, timeout.Token);

        await authenticated.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.VideoConfig, new VideoConfig("H264", 1280, 720, 30, 3_000)),
            timeout.Token);
        await authenticated.WriteAsync(
            new ProtocolFrame(ProtocolFrameType.VideoNal, ProtocolFrameFlags.KeyFrame, 1, 1, [0, 0, 0, 1, 0x65]),
            timeout.Token);
        await authenticated.WriteAsync(
            new ProtocolFrame(ProtocolFrameType.AudioPcm, ProtocolFrameFlags.None, 1, 1, [1, 2, 3, 4]),
            timeout.Token);
        await authenticated.WriteAsync(
            ProtocolFrame.Json(
                ProtocolFrameType.Telemetry,
                new DeviceTelemetry(80, false, "NONE", null, false, 10, 0, 0)),
            timeout.Token);

        await signaling.SendControlAsync(new ControlMessage(1, "request_keyframe"), timeout.Token);

        Assert.Equal(1280, (await videoConfigured.Task).Width);
        Assert.Equal(0x65, (await videoNalReceived.Task).Payload[^1]);
        Assert.Equal(4, (await audioPcmReceived.Task).Payload[3]);
        Assert.Equal(10, (await telemetryReceived.Task).EncodedFrames);
        var control = (await controlReceived.Task).Deserialize<ControlMessage>();
        Assert.Equal("request_keyframe", control.Type);

        await relay;
    }

    [Fact]
    public async Task TwoPhonesCanAuthenticateAndStreamConcurrently()
    {
        using var certificate = CreateCertificate();
        var identity = new DesktopIdentity("computer-1", "Test PC", certificate);
        var devices = new InMemoryPairedDeviceStore();
        var offers = new PairingOfferManager();
        await using var server = new PhoneCamServer(identity, devices, offers);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await server.StartAsync(0, timeout.Token);

        var tokenA = await PairAsync(server, offers, identity, "phone-a", timeout.Token);
        var tokenB = await PairAsync(server, offers, identity, "phone-b", timeout.Token);

        var started = new List<ConnectedPhoneSession>();
        var bothStarted = new TaskCompletionSource();
        server.SessionStarted += session =>
        {
            lock (started)
            {
                started.Add(session);
                if (started.Count == 2) bothStarted.TrySetResult();
            }
        };

        await using var connectionA = await ConnectAsync(server.Port, timeout.Token);
        await connectionA.WriteAsync(ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-a", tokenA, "Phone A")), timeout.Token);
        Assert.True((await connectionA.ReadAsync(timeout.Token)).Deserialize<AuthAck>().Accepted);

        await using var connectionB = await ConnectAsync(server.Port, timeout.Token);
        await connectionB.WriteAsync(ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-b", tokenB, "Phone B")), timeout.Token);
        Assert.True((await connectionB.ReadAsync(timeout.Token)).Deserialize<AuthAck>().Accepted);

        await bothStarted.Task.WaitAsync(timeout.Token);
        Assert.Equal(2, server.Sessions.Count);
        Assert.Equal(["Phone A", "Phone B"], server.Sessions.Select(s => s.PhoneName).OrderBy(name => name));

        var videoOnA = new TaskCompletionSource<ProtocolFrame>();
        var videoOnB = new TaskCompletionSource<ProtocolFrame>();
        started.Single(s => s.PhoneId == "phone-a").VideoNalReceived += frame => videoOnA.TrySetResult(frame);
        started.Single(s => s.PhoneId == "phone-b").VideoNalReceived += frame => videoOnB.TrySetResult(frame);

        await connectionA.WriteAsync(new ProtocolFrame(ProtocolFrameType.VideoNal, ProtocolFrameFlags.None, 0, 1, [0xAA]), timeout.Token);
        await connectionB.WriteAsync(new ProtocolFrame(ProtocolFrameType.VideoNal, ProtocolFrameFlags.None, 0, 1, [0xBB]), timeout.Token);

        Assert.Equal(0xAA, (await videoOnA.Task).Payload[0]);
        Assert.Equal(0xBB, (await videoOnB.Task).Payload[0]);
    }

    private static async Task<string> PairAsync(
        PhoneCamServer server,
        PairingOfferManager offers,
        DesktopIdentity identity,
        string phoneId,
        CancellationToken cancellationToken)
    {
        var offer = offers.Create("127.0.0.1", server.Port, identity.CertificateSha256);
        await using var pairing = await ConnectAsync(server.Port, cancellationToken);
        await pairing.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.PairRequest, new PairRequest(1, offer.Nonce, offer.OneTimeSecret, phoneId, phoneId)),
            cancellationToken);
        return (await pairing.ReadAsync(cancellationToken)).Deserialize<PairAck>().DeviceToken;
    }

    private static async Task ForwardFramesAsync(
        ProtocolConnection connection,
        TaskCompletionSource<ProtocolFrame> controlReceived,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            ProtocolFrame frame;
            try
            {
                frame = await connection.ReadAsync(cancellationToken);
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            if (frame.Type == ProtocolFrameType.Control)
            {
                controlReceived.TrySetResult(frame);
                return;
            }
        }
    }

    internal static async Task<ProtocolConnection> ConnectAsync(int port, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", port, cancellationToken);
        var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions { TargetHost = "PhoneCam Pro" },
            cancellationToken);
        return new ProtocolConnection(ssl);
    }

    internal static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=PhoneCam Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        return new X509Certificate2(certificate.Export(X509ContentType.Pfx));
    }
}
