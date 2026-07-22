using PhoneCam.Core;
using PhoneCam.Network;
using PhoneCam.Security;

namespace PhoneCam.Tests;

public sealed class WebRtcSignalingCodecTests
{
    [Fact]
    public void OfferAndAnswerFramesRoundTripThroughTheSameSdpWireModel()
    {
        var offer = WebRtcSignalingCodec.OfferFrame("v=0 offer-sdp");
        var answer = WebRtcSignalingCodec.AnswerFrame("v=0 answer-sdp");

        Assert.Equal(ProtocolFrameType.SdpOffer, offer.Type);
        Assert.Equal("v=0 offer-sdp", WebRtcSignalingCodec.DecodeSdp(offer).Sdp);
        Assert.Equal(ProtocolFrameType.SdpAnswer, answer.Type);
        Assert.Equal("v=0 answer-sdp", WebRtcSignalingCodec.DecodeSdp(answer).Sdp);
    }

    [Fact]
    public void IceCandidateFrameRoundTrips()
    {
        var candidate = new IceCandidateMessage(1, "0", 0, "candidate:1 1 UDP 1 10.0.0.2 5600 typ host");
        var frame = WebRtcSignalingCodec.IceCandidateFrame(candidate);

        Assert.Equal(ProtocolFrameType.IceCandidate, frame.Type);
        var decoded = WebRtcSignalingCodec.DecodeIceCandidate(frame);
        Assert.Equal(candidate.SdpMid, decoded.SdpMid);
        Assert.Equal(candidate.SdpMLineIndex, decoded.SdpMLineIndex);
        Assert.Equal(candidate.Candidate, decoded.Candidate);
    }

    [Fact]
    public void DecodeSdpRejectsNonSdpFrames()
    {
        var candidateFrame = WebRtcSignalingCodec.IceCandidateFrame(new IceCandidateMessage(1, null, 0, "x"));
        Assert.Throws<ProtocolException>(() => WebRtcSignalingCodec.DecodeSdp(candidateFrame));
    }

    [Fact]
    public async Task ServerRoutesInboundOfferAndIceCandidateToSignalingEvents()
    {
        await using var session = await AuthenticatedTestSession.OpenAsync();

        var offerReceived = new TaskCompletionSource<SdpMessage>();
        var candidateReceived = new TaskCompletionSource<IceCandidateMessage>();
        ISignalingTransport signaling = session.Session;
        signaling.SdpOfferReceived += offer => offerReceived.TrySetResult(offer);
        signaling.IceCandidateReceived += candidate => candidateReceived.TrySetResult(candidate);

        await session.Phone.WriteAsync(WebRtcSignalingCodec.OfferFrame("v=0 phone-offer"), session.Cancellation);
        await session.Phone.WriteAsync(
            WebRtcSignalingCodec.IceCandidateFrame(new IceCandidateMessage(1, "0", 0, "candidate:1 1 UDP 1 10.0.0.2 5600 typ host")),
            session.Cancellation);

        Assert.Equal("v=0 phone-offer", (await offerReceived.Task).Sdp);
        Assert.Equal("candidate:1 1 UDP 1 10.0.0.2 5600 typ host", (await candidateReceived.Task).Candidate);
    }

    [Fact]
    public async Task ServerSendsSdpAnswerAndIceCandidateToThePhone()
    {
        await using var session = await AuthenticatedTestSession.OpenAsync();
        ISignalingTransport signaling = session.Session;

        await signaling.SendSdpAnswerAsync("v=0 desktop-answer", session.Cancellation);
        await signaling.SendIceCandidateAsync(new IceCandidateMessage(1, "0", 0, "candidate:2 1 UDP 1 192.168.1.5 5600 typ host"), session.Cancellation);

        var answer = WebRtcSignalingCodec.DecodeSdp(await session.Phone.ReadAsync(session.Cancellation));
        var candidate = WebRtcSignalingCodec.DecodeIceCandidate(await session.Phone.ReadAsync(session.Cancellation));
        Assert.Equal("v=0 desktop-answer", answer.Sdp);
        Assert.Equal("candidate:2 1 UDP 1 192.168.1.5 5600 typ host", candidate.Candidate);
    }
}

/// <summary>Shared helper: pairs a phone, authenticates it, and returns the live server/session/phone-side connection.</summary>
public sealed class AuthenticatedTestSession : IAsyncDisposable
{
    public required PhoneCamServer Server { get; init; }
    public required ConnectedPhoneSession Session { get; init; }
    public required ProtocolConnection Phone { get; init; }
    public required CancellationToken Cancellation { get; init; }
    private CancellationTokenSource? _timeout;

    public static async Task<AuthenticatedTestSession> OpenAsync()
    {
        var certificate = PhoneCamServerTests.CreateCertificate();
        var identity = new DesktopIdentity("computer-1", "Test PC", certificate);
        var devices = new InMemoryPairedDeviceStore();
        var offers = new PairingOfferManager();
        var server = new PhoneCamServer(identity, devices, offers);
        var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sessionStarted = new TaskCompletionSource<ConnectedPhoneSession>();
        server.SessionStarted += started => sessionStarted.TrySetResult(started);
        await server.StartAsync(0, timeout.Token);
        var offer = offers.Create("127.0.0.1", server.Port, identity.CertificateSha256);

        string token;
        await using (var pairing = await PhoneCamServerTests.ConnectAsync(server.Port, timeout.Token))
        {
            await pairing.WriteAsync(
                ProtocolFrame.Json(ProtocolFrameType.PairRequest, new PairRequest(1, offer.Nonce, offer.OneTimeSecret, "phone-1", "Test Phone")),
                timeout.Token);
            token = (await pairing.ReadAsync(timeout.Token)).Deserialize<PairAck>().DeviceToken;
        }

        var phone = await PhoneCamServerTests.ConnectAsync(server.Port, timeout.Token);
        await phone.WriteAsync(
            ProtocolFrame.Json(ProtocolFrameType.AuthRequest, new AuthRequest(1, "phone-1", token, "Test Phone")),
            timeout.Token);
        var ack = (await phone.ReadAsync(timeout.Token)).Deserialize<AuthAck>();
        if (!ack.Accepted) throw new InvalidOperationException("Test authentication was rejected.");
        var session = await sessionStarted.Task;

        return new AuthenticatedTestSession { Server = server, Session = session, Phone = phone, Cancellation = timeout.Token, _timeout = timeout };
    }

    public async ValueTask DisposeAsync()
    {
        await Phone.DisposeAsync();
        await Server.DisposeAsync();
        _timeout?.Dispose();
    }
}
