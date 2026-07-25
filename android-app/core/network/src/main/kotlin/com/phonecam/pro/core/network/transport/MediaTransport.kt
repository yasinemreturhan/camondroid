package com.phonecam.pro.core.network.transport

import java.io.Closeable

/**
 * Codec-agnostic video sample ready for delivery over any [MediaTransport].
 * [captureTimestampNanos] anchors video and audio to the same monotonic clock
 * domain so a future WebRTC transport can derive RTP timestamps and A/V sync
 * without depending on MediaCodec-specific types.
 */
data class VideoFramePacket(
    val payload: ByteArray,
    val captureTimestampNanos: Long,
    val presentationTimeUs: Long,
    val keyFrame: Boolean,
    val codecConfig: Boolean,
)

/** Codec-agnostic audio sample ready for delivery over any [MediaTransport]. */
data class AudioFramePacket(
    val payload: ByteArray,
    val captureTimestampNanos: Long,
)

/**
 * Video/audio media channel, deliberately separate from [SignalingTransport] so a
 * WebRTC RTP/DTLS-SRTP implementation can replace only this half of the session
 * (see docs/transport-evolution.md, phase T1).
 */
interface MediaTransport : Closeable {
    suspend fun sendVideoFrame(frame: VideoFramePacket)

    suspend fun sendAudioFrame(frame: AudioFramePacket)
}
