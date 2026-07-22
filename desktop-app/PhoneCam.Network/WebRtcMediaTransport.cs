using PhoneCam.Core;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace PhoneCam.Network;

/// <summary>
/// Media transport backed by a real WebRTC <see cref="RTCPeerConnection"/> (SIPSorcery),
/// implementing the same <see cref="IMediaTransport"/> contract as <c>Pcp1Transport</c> so
/// existing consumers (e.g. MainWindow's VideoNalReceived wiring) do not change when the
/// media transport is swapped (T2 spike, see docs/transport-evolution.md). Video only for
/// this spike: audio still needs an Opus encoder added to the Android capture pipeline
/// before it can ride RTP instead of PCP1's raw PCM frames.
/// </summary>
public sealed class WebRtcMediaTransport : IMediaTransport, IAsyncDisposable
{
    private const int VideoPayloadId = 102;
    private const int VideoClockRateHz = 90000;

    /// <summary>
    /// Baseline profile, non-interleaved (FU-A) packetization: the one H.264 mode every WebRTC
    /// implementation, including Android's, is guaranteed to support. Leaving this fmtp empty
    /// left the two sides' packetization-mode/profile-level-id unstated, which is a well-known
    /// source of "connects and receives bytes but never produces a picture" in cross-stack H.264
    /// WebRTC interop (SIPSorcery here vs. Google's native WebRTC on Android).
    /// </summary>
    private const string VideoFmtp = "packetization-mode=1;profile-level-id=42e01f";

    private readonly RTCPeerConnection _peerConnection;

    public event Action<ProtocolFrame>? VideoNalReceived;
#pragma warning disable CS0067 // audio needs an Opus encoder on the Android side before this spike can wire it
    public event Action<ProtocolFrame>? AudioPcmReceived;
#pragma warning restore CS0067

    /// <summary>Fires a ready-to-send <see cref="IceCandidateMessage"/> -- see <see cref="ToWireMessage"/>.</summary>
    public event Action<IceCandidateMessage>? LocalIceCandidateGathered;

    public WebRtcMediaTransport(RTCConfiguration? configuration = null)
    {
        _peerConnection = new RTCPeerConnection(configuration ?? new RTCConfiguration());
        var videoFormat = new VideoFormat(VideoCodecsEnum.H264, VideoPayloadId, VideoClockRateHz, VideoFmtp);
        _peerConnection.addTrack(new MediaStreamTrack(videoFormat, MediaStreamStatusEnum.RecvOnly));
        _peerConnection.OnVideoFrameReceived += (_, _, payload, _) =>
            VideoNalReceived?.Invoke(new ProtocolFrame(ProtocolFrameType.VideoNal, H264AnnexB.DetectFlags(payload), 0, 0, payload));
        _peerConnection.onicecandidate += candidate =>
        {
            if (candidate is null) return;
            LocalIceCandidateGathered?.Invoke(ToWireMessage(candidate));
        };
    }

    /// <summary>
    /// SIPSorcery's own <c>candidate</c> string omits the "candidate:" SDP-attribute prefix
    /// that the wire format (and Google's real WebRTC on Android) requires, and its sdpMid is
    /// always null since it only sets sdpMLineIndex. A real device crashed with "RTC_CHECK
    /// failed: !env-&gt;ExceptionCheck()" inside Java_org_webrtc_PeerConnection_nativeAddIceCandidate
    /// because of this -- confirmed by generating a real SIPSorcery answer/candidate pair and
    /// inspecting it directly, not guessed. This session only ever has one video m-line, so a
    /// missing mid defaults to "0" to match the mid SIPSorcery actually negotiates.
    /// </summary>
    public static IceCandidateMessage ToWireMessage(RTCIceCandidate candidate)
    {
        var sdpMid = string.IsNullOrEmpty(candidate.sdpMid) ? "0" : candidate.sdpMid;
        return new IceCandidateMessage(PhoneCamProtocol.Version, sdpMid, candidate.sdpMLineIndex, "candidate:" + candidate.candidate);
    }

    public RTCPeerConnectionState ConnectionState => _peerConnection.connectionState;

    /// <summary>
    /// The old PCP1 "request_keyframe" CONTROL message targets Android's now-unused
    /// H264SurfaceEncoder and is a no-op when WebRTC is driving the camera instead -- a decoder
    /// restart (e.g. the user rotating the preview, which recreates FfmpegVideoPipeline) never
    /// got a fresh keyframe and the screen just stayed blank. WebRTC has its own standard
    /// mechanism for this: an RTCP PLI (Picture Loss Indication), which Android's real WebRTC
    /// already advertises support for in its offer ("a=rtcp-fb:96 ... nack pli") and responds to
    /// by encoding a new keyframe, no app-level control message required.
    /// </summary>
    public void RequestKeyFrame()
    {
        var senderSsrc = _peerConnection.VideoLocalTrack?.Ssrc ?? 0;
        var mediaSsrc = _peerConnection.VideoRemoteTrack?.Ssrc ?? 0;
        if (mediaSsrc == 0) return;
        _peerConnection.SendRtcpFeedback(SDPMediaTypesEnum.video, new RTCPFeedback(senderSsrc, mediaSsrc, PSFBFeedbackTypesEnum.PLI));
    }

    /// <summary>Applies the phone's SDP offer and returns the answer to send back over signaling.</summary>
    public async Task<string> CreateAnswerAsync(string remoteOfferSdp)
    {
        var offer = new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = remoteOfferSdp };
        var setResult = _peerConnection.setRemoteDescription(offer);
        if (setResult != SetDescriptionResultEnum.OK)
            throw new ProtocolException($"Failed to apply remote SDP offer: {setResult}");
        var answer = _peerConnection.createAnswer(new RTCAnswerOptions());
        await _peerConnection.setLocalDescription(answer).ConfigureAwait(false);
        return answer.sdp;
    }

    public void AddRemoteIceCandidate(IceCandidateMessage candidate) => _peerConnection.addIceCandidate(
        new RTCIceCandidateInit
        {
            candidate = candidate.Candidate,
            sdpMid = candidate.SdpMid,
            sdpMLineIndex = (ushort)candidate.SdpMLineIndex,
        });

    public async ValueTask DisposeAsync()
    {
        _peerConnection.close();
        await Task.CompletedTask;
    }
}

/// <summary>Scans an Annex-B H.264 byte stream for NAL unit types relevant to PCP1's frame flags.</summary>
public static class H264AnnexB
{
    public static ushort DetectFlags(byte[] annexB)
    {
        ushort flags = ProtocolFrameFlags.None;
        var index = 0;
        while (index + 3 < annexB.Length)
        {
            var startCodeLength = StartCodeLengthAt(annexB, index);
            if (startCodeLength == 0)
            {
                index++;
                continue;
            }
            var nalUnitOffset = index + startCodeLength;
            if (nalUnitOffset >= annexB.Length) break;
            var nalType = annexB[nalUnitOffset] & 0x1F;
            if (nalType == 5) flags |= ProtocolFrameFlags.KeyFrame;
            if (nalType is 7 or 8) flags |= ProtocolFrameFlags.CodecConfig;
            index = nalUnitOffset;
        }
        return flags;
    }

    private static int StartCodeLengthAt(byte[] data, int index)
    {
        if (index + 4 <= data.Length && data[index] == 0 && data[index + 1] == 0 && data[index + 2] == 0 && data[index + 3] == 1)
            return 4;
        if (index + 3 <= data.Length && data[index] == 0 && data[index + 1] == 0 && data[index + 2] == 1)
            return 3;
        return 0;
    }
}
