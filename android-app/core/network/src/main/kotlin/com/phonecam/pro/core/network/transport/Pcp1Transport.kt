package com.phonecam.pro.core.network.transport

import com.phonecam.pro.core.network.ProtocolConnection
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.ProtocolFrameFlags
import com.phonecam.pro.core.network.ProtocolFrameType
import java.util.concurrent.atomic.AtomicLong

/**
 * [SignalingTransport] and [MediaTransport] backed by a single pinned-TLS
 * [ProtocolConnection], matching today's production wire format exactly. Sequence
 * numbers are a PCP1-specific concern owned here, not by callers, since a future
 * WebRTC [MediaTransport] would use RTP sequencing instead.
 */
class Pcp1Transport(private val connection: ProtocolConnection) : SignalingTransport, MediaTransport {
    private val videoSequence = AtomicLong()
    private val audioSequence = AtomicLong()

    override suspend fun send(frame: ProtocolFrame) = connection.write(frame)

    override suspend fun receive(): ProtocolFrame = connection.read()

    override suspend fun sendVideoFrame(frame: VideoFramePacket) {
        val flags = (if (frame.keyFrame) ProtocolFrameFlags.KEY_FRAME else 0) or
            (if (frame.codecConfig) ProtocolFrameFlags.CODEC_CONFIG else 0)
        connection.write(
            ProtocolFrame(
                type = ProtocolFrameType.VIDEO_NAL,
                flags = flags,
                timestampUs = frame.presentationTimeUs,
                sequence = videoSequence.incrementAndGet(),
                payload = frame.payload,
            ),
        )
    }

    override suspend fun sendAudioFrame(frame: AudioFramePacket) {
        connection.write(
            ProtocolFrame(
                type = ProtocolFrameType.AUDIO_PCM,
                timestampUs = frame.captureTimestampNanos / 1_000,
                sequence = audioSequence.incrementAndGet(),
                payload = frame.payload,
            ),
        )
    }

    override fun close() = connection.close()
}
