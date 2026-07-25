package com.phonecam.pro.core.network.transport

import com.phonecam.pro.core.network.PhoneCamProtocolJson
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.ProtocolFrameType
import com.phonecam.pro.core.network.WireIceCandidate
import com.phonecam.pro.core.network.WireSdp
import kotlinx.serialization.encodeToString

/**
 * Encodes/decodes WebRTC SDP offer/answer and ICE candidate exchange as [ProtocolFrame]s so
 * they travel over the existing [SignalingTransport] (pinned TLS), matching the decision in
 * docs/transport-evolution.md that signaling stays on TLS regardless of the media transport.
 */
object WebRtcSignalingCodec {
    private val json = PhoneCamProtocolJson

    fun offerFrame(sdp: String): ProtocolFrame = ProtocolFrame(
        type = ProtocolFrameType.SDP_OFFER,
        payload = json.encodeToString(WireSdp(sdp = sdp)).encodeToByteArray(),
    )

    fun answerFrame(sdp: String): ProtocolFrame = ProtocolFrame(
        type = ProtocolFrameType.SDP_ANSWER,
        payload = json.encodeToString(WireSdp(sdp = sdp)).encodeToByteArray(),
    )

    fun iceCandidateFrame(candidate: WireIceCandidate): ProtocolFrame = ProtocolFrame(
        type = ProtocolFrameType.ICE_CANDIDATE,
        payload = json.encodeToString(candidate).encodeToByteArray(),
    )

    fun decodeSdp(frame: ProtocolFrame): WireSdp {
        require(frame.type == ProtocolFrameType.SDP_OFFER || frame.type == ProtocolFrameType.SDP_ANSWER) {
            "Frame is not an SDP message: ${frame.type}"
        }
        return json.decodeFromString(frame.payload.decodeToString())
    }

    fun decodeIceCandidate(frame: ProtocolFrame): WireIceCandidate {
        require(frame.type == ProtocolFrameType.ICE_CANDIDATE) { "Frame is not an ICE candidate: ${frame.type}" }
        return json.decodeFromString(frame.payload.decodeToString())
    }
}
