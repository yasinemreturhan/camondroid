using PhoneCam.Core;

namespace PhoneCam.Network;

/// <summary>
/// Encodes/decodes WebRTC SDP offer/answer and ICE candidate exchange as <see cref="ProtocolFrame"/>s
/// so they travel over the existing <see cref="ISignalingTransport"/> (pinned TLS), matching the
/// decision in docs/transport-evolution.md that signaling stays on TLS regardless of the media
/// transport.
/// </summary>
public static class WebRtcSignalingCodec
{
    public static ProtocolFrame OfferFrame(string sdp) =>
        ProtocolFrame.Json(ProtocolFrameType.SdpOffer, new SdpMessage(PhoneCamProtocol.Version, sdp));

    public static ProtocolFrame AnswerFrame(string sdp) =>
        ProtocolFrame.Json(ProtocolFrameType.SdpAnswer, new SdpMessage(PhoneCamProtocol.Version, sdp));

    public static ProtocolFrame IceCandidateFrame(IceCandidateMessage candidate) =>
        ProtocolFrame.Json(ProtocolFrameType.IceCandidate, candidate);

    public static SdpMessage DecodeSdp(ProtocolFrame frame)
    {
        if (frame.Type is not (ProtocolFrameType.SdpOffer or ProtocolFrameType.SdpAnswer))
            throw new ProtocolException($"Frame is not an SDP message: {frame.Type}");
        return frame.Deserialize<SdpMessage>();
    }

    public static IceCandidateMessage DecodeIceCandidate(ProtocolFrame frame)
    {
        if (frame.Type != ProtocolFrameType.IceCandidate)
            throw new ProtocolException($"Frame is not an ICE candidate: {frame.Type}");
        return frame.Deserialize<IceCandidateMessage>();
    }
}
