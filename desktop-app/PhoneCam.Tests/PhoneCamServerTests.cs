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
    public async Task IdleConnectionIsReleasedSoThePhoneCanReconnect()
    {
        using var certificate = CreateCertificate();
        var identity = new DesktopIdentity("computer-1", "Test PC", certificate);
        var devices = new InMemoryPairedDeviceStore();
        var offers = new PairingOfferManager();
        await using var server = new PhoneCamServer(identity, devices, offers, TimeSpan.FromMilliseconds(200));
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

        var disconnected = new TaskCompletionSource();
        server.PhoneDisconnected += () => disconnected.TrySetResult();

        // Authenticate but never send another frame, simulating a cable pull: the socket stays
        // open (no FIN/RST) while the phone is simply gone. Left undisposed on purpose.
        var stale = await ConnectAsync(server.Port, timeout.Token);
        await stale.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-1", token, "Test Phone")),
            timeout.Token);
        var staleAck = (await stale.ReadAsync(timeout.Token)).Deserialize<AuthAck>();
        Assert.True(staleAck.Accepted);

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await using var reconnected = await ConnectAsync(server.Port, timeout.Token);
        await reconnected.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-1", token, "Test Phone")),
            timeout.Token);
        var reconnectedAck = (await reconnected.ReadAsync(timeout.Token)).Deserialize<AuthAck>();

        Assert.True(reconnectedAck.Accepted);
        await stale.DisposeAsync();
    }

    private static async Task<ProtocolConnection> ConnectAsync(int port, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", port, cancellationToken);
        var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(
            new SslClientAuthenticationOptions { TargetHost = "PhoneCam Pro" },
            cancellationToken);
        return new ProtocolConnection(ssl);
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=PhoneCam Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        return new X509Certificate2(certificate.Export(X509ContentType.Pfx));
    }
}
