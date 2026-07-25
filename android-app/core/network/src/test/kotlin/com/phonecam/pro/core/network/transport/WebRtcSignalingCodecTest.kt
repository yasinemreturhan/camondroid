package com.phonecam.pro.core.network.transport

import com.phonecam.pro.core.network.ProtocolFrameType
import com.phonecam.pro.core.network.WireIceCandidate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class WebRtcSignalingCodecTest {
    @Test
    fun `offer and answer frames round trip through the same SDP wire model`() {
        val offer = WebRtcSignalingCodec.offerFrame("v=0 offer-sdp")
        val answer = WebRtcSignalingCodec.answerFrame("v=0 answer-sdp")

        assertEquals(ProtocolFrameType.SDP_OFFER, offer.type)
        assertEquals("v=0 offer-sdp", WebRtcSignalingCodec.decodeSdp(offer).sdp)
        assertEquals(ProtocolFrameType.SDP_ANSWER, answer.type)
        assertEquals("v=0 answer-sdp", WebRtcSignalingCodec.decodeSdp(answer).sdp)
    }

    @Test
    fun `ice candidate frame round trips`() {
        val candidate = WireIceCandidate(sdpMid = "0", sdpMLineIndex = 0, candidate = "candidate:1 1 UDP 1 10.0.0.2 5600 typ host")
        val frame = WebRtcSignalingCodec.iceCandidateFrame(candidate)

        assertEquals(ProtocolFrameType.ICE_CANDIDATE, frame.type)
        val decoded = WebRtcSignalingCodec.decodeIceCandidate(frame)
        assertEquals(candidate.sdpMid, decoded.sdpMid)
        assertEquals(candidate.sdpMLineIndex, decoded.sdpMLineIndex)
        assertEquals(candidate.candidate, decoded.candidate)
    }

    @Test
    fun `decodeSdp rejects non-SDP frames`() {
        val candidateFrame = WebRtcSignalingCodec.iceCandidateFrame(
            WireIceCandidate(sdpMid = null, sdpMLineIndex = 0, candidate = "x"),
        )
        assertThrows(IllegalArgumentException::class.java) { WebRtcSignalingCodec.decodeSdp(candidateFrame) }
    }
}
