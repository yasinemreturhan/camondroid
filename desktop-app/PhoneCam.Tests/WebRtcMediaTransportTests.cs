using PhoneCam.Core;
using PhoneCam.Network;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace PhoneCam.Tests;

public sealed class WebRtcMediaTransportTests
{
    [Fact]
    public async Task ReceivesVideoFrameFromARealPeerConnectionWithKeyFrameFlagDetected()
    {
        await using var transport = new WebRtcMediaTransport();
        await using var phone = new FakePhonePeer();

        var videoNal = new TaskCompletionSource<ProtocolFrame>();
        transport.VideoNalReceived += frame => videoNal.TrySetResult(frame);
        transport.LocalIceCandidateGathered += candidate => phone.AddRemoteIceCandidate(candidate.ToString(), candidate.sdpMid, candidate.sdpMLineIndex);
        phone.OnLocalIceCandidate += (candidate, sdpMid, sdpMLineIndex) =>
            transport.AddRemoteIceCandidate(new IceCandidateMessage(PhoneCamProtocol.Version, sdpMid, sdpMLineIndex, candidate));

        var offerSdp = phone.CreateOffer();
        var answerSdp = await transport.CreateAnswerAsync(offerSdp);
        phone.SetRemoteAnswer(answerSdp);

        await phone.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        var keyFrame = BuildAnnexBFrame(nalType: 5, payloadSize: 20_000);
        phone.SendVideo(keyFrame);

        var received = await videoNal.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ProtocolFrameType.VideoNal, received.Type);
        Assert.Equal(ProtocolFrameFlags.KeyFrame, received.Flags);
        Assert.Equal(keyFrame, received.Payload);
    }

    [Theory]
    [InlineData(5, ProtocolFrameFlags.KeyFrame)]
    [InlineData(7, ProtocolFrameFlags.CodecConfig)]
    [InlineData(8, ProtocolFrameFlags.CodecConfig)]
    [InlineData(1, ProtocolFrameFlags.None)]
    public void DetectFlagsIdentifiesKeyFrameAndCodecConfigNalUnits(int nalType, ushort expectedFlags)
    {
        var frame = BuildAnnexBFrame(nalType, payloadSize: 16);
        Assert.Equal(expectedFlags, H264AnnexB.DetectFlags(frame));
    }

    private static byte[] BuildAnnexBFrame(int nalType, int payloadSize)
    {
        var random = new Random(42);
        var payload = new byte[payloadSize];
        random.NextBytes(payload);
        var frame = new byte[5 + payload.Length];
        frame[0] = 0; frame[1] = 0; frame[2] = 0; frame[3] = 1;
        frame[4] = (byte)nalType;
        Array.Copy(payload, 0, frame, 5, payload.Length);
        return frame;
    }
}

/// <summary>Minimal SIPSorcery peer standing in for the Android phone side, not yet implemented.</summary>
internal sealed class FakePhonePeer : IAsyncDisposable
{
    private readonly RTCPeerConnection _peerConnection = new(new RTCConfiguration());

    public event Action<string, string?, ushort>? OnLocalIceCandidate;

    public FakePhonePeer()
    {
        var videoFormat = new VideoFormat(VideoCodecsEnum.H264, 102, 90000, string.Empty);
        _peerConnection.addTrack(new MediaStreamTrack(videoFormat, MediaStreamStatusEnum.SendOnly));
        _peerConnection.onicecandidate += candidate =>
        {
            if (candidate is not null) OnLocalIceCandidate?.Invoke(candidate.ToString(), candidate.sdpMid, candidate.sdpMLineIndex);
        };
    }

    public string CreateOffer()
    {
        var offer = _peerConnection.createOffer(new RTCOfferOptions());
        _peerConnection.setLocalDescription(offer).GetAwaiter().GetResult();
        return offer.sdp;
    }

    public void SetRemoteAnswer(string answerSdp) =>
        _peerConnection.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.answer, sdp = answerSdp });

    public void AddRemoteIceCandidate(string candidate, string? sdpMid, ushort sdpMLineIndex) =>
        _peerConnection.addIceCandidate(new RTCIceCandidateInit { candidate = candidate, sdpMid = sdpMid, sdpMLineIndex = sdpMLineIndex });

    public async Task WaitConnectedAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (_peerConnection.connectionState != RTCPeerConnectionState.connected)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Delay(50, cts.Token);
        }
    }

    public void SendVideo(byte[] annexBFrame) => _peerConnection.SendVideo(3000, annexBFrame);

    public async ValueTask DisposeAsync()
    {
        _peerConnection.close();
        await Task.CompletedTask;
    }
}
