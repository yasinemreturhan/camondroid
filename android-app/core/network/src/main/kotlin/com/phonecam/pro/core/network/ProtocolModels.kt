package com.phonecam.pro.core.network

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

const val PROTOCOL_VERSION = 1
const val MAX_PROTOCOL_PAYLOAD_BYTES = 16 * 1024 * 1024

enum class ProtocolFrameType(val wireValue: Int) {
    PAIR_REQUEST(1),
    PAIR_ACK(2),
    AUTH_REQUEST(3),
    AUTH_ACK(4),
    VIDEO_CONFIG(10),
    VIDEO_NAL(11),
    TELEMETRY(12),
    AUDIO_CONFIG(13),
    AUDIO_PCM(14),
    CONTROL(20),
    PING(30),
    PONG(31),
    ERROR(40),
    END(41),
    SDP_OFFER(50),
    SDP_ANSWER(51),
    ICE_CANDIDATE(52);

    companion object {
        fun fromWireValue(value: Int): ProtocolFrameType = entries.firstOrNull { it.wireValue == value }
            ?: throw ProtocolException("Unknown frame type: $value")
    }
}

object ProtocolFrameFlags {
    const val NONE = 0
    const val KEY_FRAME = 1
    const val CODEC_CONFIG = 1 shl 1
}

data class ProtocolFrame(
    val type: ProtocolFrameType,
    val flags: Int = ProtocolFrameFlags.NONE,
    val timestampUs: Long = 0,
    val sequence: Long = 0,
    val payload: ByteArray = byteArrayOf(),
)

@Serializable
data class PairRequest(
    val version: Int = PROTOCOL_VERSION,
    val nonce: String,
    val oneTimeSecret: String,
    val phoneId: String,
    val phoneName: String,
)

@Serializable
data class PairAck(
    val version: Int,
    val computerId: String,
    val computerName: String,
    val deviceToken: String,
)

@Serializable
data class AuthRequest(
    val version: Int = PROTOCOL_VERSION,
    val phoneId: String,
    val deviceToken: String,
    val phoneName: String,
)

@Serializable
data class AuthAck(
    val accepted: Boolean,
    val sessionId: String,
    val computerName: String,
    val reason: String? = null,
)

@Serializable
data class WireVideoConfig(
    val codec: String = "H264",
    val width: Int,
    val height: Int,
    val fps: Int,
    val bitrateKbps: Int,
)

@Serializable
data class WireAudioConfig(
    val codec: String = "PCM_S16LE",
    val sampleRate: Int,
    val channels: Int,
    val bitsPerSample: Int,
)

@Serializable
data class WireTelemetry(
    val batteryPercent: Int?,
    val charging: Boolean,
    val thermalStatus: String,
    val thermalHeadroom: Float?,
    val powerSaveMode: Boolean,
    val encodedFrames: Long,
    val droppedFrames: Long,
    val reconnectAttempt: Int,
)

@Serializable
data class WireControl(
    val version: Int = PROTOCOL_VERSION,
    val type: String,
    val cameraId: String? = null,
    val bitrateKbps: Int? = null,
    val torchEnabled: Boolean? = null,
    val microphoneEnabled: Boolean? = null,
)

@Serializable
data class WireError(
    val code: String,
    val message: String,
    val retryable: Boolean,
)

@Serializable
data class WireSdp(
    val version: Int = PROTOCOL_VERSION,
    val sdp: String,
)

@Serializable
data class WireIceCandidate(
    val version: Int = PROTOCOL_VERSION,
    val sdpMid: String?,
    val sdpMLineIndex: Int,
    val candidate: String,
)

class ProtocolException(message: String) : Exception(message)

@Serializable
data class PairingQrPayload(
    val host: String,
    val port: Int,
    val certificateSha256: String,
    val nonce: String,
    val oneTimeSecret: String,
    @SerialName("expires") val expiresAtUnixSeconds: Long,
)
