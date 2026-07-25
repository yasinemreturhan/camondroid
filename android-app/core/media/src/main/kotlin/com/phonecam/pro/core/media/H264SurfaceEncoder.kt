package com.phonecam.pro.core.media

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Bundle
import android.os.Handler
import android.os.HandlerThread
import android.view.Surface
import com.phonecam.pro.core.common.VideoProfile
import java.nio.ByteBuffer
import java.util.concurrent.ConcurrentHashMap

data class EncodedVideoFrame(
    val annexB: ByteArray,
    val presentationTimeUs: Long,
    val keyFrame: Boolean,
    val codecConfig: Boolean,
    /** Monotonic clock capture reference (System.nanoTime()), same domain as [PcmAudioFrame]. */
    val captureTimestampNanos: Long = System.nanoTime(),
)

/** Hardware-first H.264 encoder with a Surface input and non-blocking output callback. */
class H264SurfaceEncoder {
    private val codecThread = HandlerThread("phonecam-h264-encoder").apply { start() }
    private val codecHandler = Handler(codecThread.looper)
    private var codec: MediaCodec? = null
    private var inputSurface: Surface? = null
    private var codecSpecificData = byteArrayOf()

    fun start(
        profile: VideoProfile,
        bitrateKbps: Int,
        onFrame: (EncodedVideoFrame) -> Unit,
        onError: (Throwable) -> Unit,
    ): Surface {
        check(codec == null) { "Encoder already started" }
        val codecInfo = selectEncoder(profile)
            ?: throw IllegalStateException("No H.264 Surface encoder supports ${profile.id}")
        val mediaFormat = MediaFormat.createVideoFormat(
            MediaFormat.MIMETYPE_VIDEO_AVC,
            profile.size.width,
            profile.size.height,
        ).apply {
            setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
            setInteger(MediaFormat.KEY_BIT_RATE, bitrateKbps * 1_000)
            setInteger(MediaFormat.KEY_FRAME_RATE, profile.fps)
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, KEYFRAME_INTERVAL_SECONDS)
            setInteger(MediaFormat.KEY_BITRATE_MODE, MediaCodecInfo.EncoderCapabilities.BITRATE_MODE_CBR)
            setInteger(MediaFormat.KEY_PRIORITY, 0)
            setInteger(MediaFormat.KEY_MAX_B_FRAMES, 0)
        }
        val createdCodec = MediaCodec.createByCodecName(codecInfo.name)
        createdCodec.setCallback(object : MediaCodec.Callback() {
            override fun onInputBufferAvailable(codec: MediaCodec, index: Int) = Unit

            override fun onOutputBufferAvailable(codec: MediaCodec, index: Int, info: MediaCodec.BufferInfo) {
                try {
                    val buffer = codec.getOutputBuffer(index)
                    if (buffer != null && info.size > 0) {
                        buffer.position(info.offset)
                        buffer.limit(info.offset + info.size)
                        val sample = ByteArray(info.size)
                        buffer.get(sample)
                        val keyFrame = info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME != 0
                        val config = info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0
                        val annexB = AnnexB.normalize(sample)
                        val completeSample = if (keyFrame && codecSpecificData.isNotEmpty() && !config) {
                            codecSpecificData + annexB
                        } else {
                            annexB
                        }
                        onFrame(EncodedVideoFrame(completeSample, info.presentationTimeUs, keyFrame, config))
                    }
                } catch (throwable: Throwable) {
                    onError(throwable)
                } finally {
                    runCatching { codec.releaseOutputBuffer(index, false) }
                }
            }

            override fun onError(codec: MediaCodec, exception: MediaCodec.CodecException) {
                onError(exception)
            }

            override fun onOutputFormatChanged(codec: MediaCodec, format: MediaFormat) {
                codecSpecificData = listOfNotNull(format.getByteBuffer("csd-0"), format.getByteBuffer("csd-1"))
                    .fold(byteArrayOf()) { accumulated, buffer -> accumulated + AnnexB.normalize(buffer.copyBytes()) }
            }
        }, codecHandler)
        createdCodec.configure(mediaFormat, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
        val surface = createdCodec.createInputSurface()
        createdCodec.start()
        codec = createdCodec
        inputSurface = surface
        return surface
    }

    fun requestKeyFrame() {
        runCatching {
            codec?.setParameters(Bundle().apply {
                putInt(MediaCodec.PARAMETER_KEY_REQUEST_SYNC_FRAME, 0)
            })
        }
    }

    fun setBitrateKbps(bitrateKbps: Int) {
        if (bitrateKbps <= 0) return
        runCatching {
            codec?.setParameters(Bundle().apply {
                putInt(MediaCodec.PARAMETER_KEY_VIDEO_BITRATE, bitrateKbps * 1_000)
            })
        }
    }

    fun stop() {
        val activeCodec = codec
        codec = null
        runCatching { activeCodec?.stop() }
        runCatching { activeCodec?.release() }
        runCatching { inputSurface?.release() }
        inputSurface = null
        codecSpecificData = byteArrayOf()
    }

    fun close() {
        stop()
        codecThread.quitSafely()
    }

    private fun selectEncoder(profile: VideoProfile): MediaCodecInfo? {
        return H264EncoderCapabilities.findEncoder(profile)
    }

    private fun ByteBuffer.copyBytes(): ByteArray {
        val duplicate = duplicate()
        val bytes = ByteArray(duplicate.remaining())
        duplicate.get(bytes)
        return bytes
    }

    private companion object {
        const val KEYFRAME_INTERVAL_SECONDS = 1
    }
}

/** Reports only H.264 profiles supported by a Surface-input encoder on this device. */
object H264EncoderCapabilities {
    private val supportCache = ConcurrentHashMap<String, Boolean>()

    fun supports(profile: VideoProfile): Boolean = supportCache.getOrPut(profile.id) {
        findEncoder(profile) != null
    }

    internal fun findEncoder(profile: VideoProfile): MediaCodecInfo? =
        MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos
            .asSequence()
            .filter { it.isEncoder }
            .filter { MediaFormat.MIMETYPE_VIDEO_AVC in it.supportedTypes }
            .filter { info ->
                runCatching {
                    val capabilities = info.getCapabilitiesForType(MediaFormat.MIMETYPE_VIDEO_AVC)
                    MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface in capabilities.colorFormats &&
                        capabilities.videoCapabilities.areSizeAndRateSupported(
                            profile.size.width,
                            profile.size.height,
                            profile.fps.toDouble(),
                        )
                }.getOrDefault(false)
            }
            .sortedByDescending { it.isHardwareAccelerated }
            .firstOrNull()
}

internal object AnnexB {
    private val startCode = byteArrayOf(0, 0, 0, 1)

    fun normalize(sample: ByteArray): ByteArray {
        if (sample.size >= 4 && sample[0] == 0.toByte() && sample[1] == 0.toByte() &&
            (sample[2] == 1.toByte() || (sample[2] == 0.toByte() && sample[3] == 1.toByte()))
        ) {
            return sample
        }
        val converted = ArrayList<Byte>(sample.size + 16)
        var offset = 0
        while (offset + 4 <= sample.size) {
            val nalLength = ((sample[offset].toInt() and 0xff) shl 24) or
                ((sample[offset + 1].toInt() and 0xff) shl 16) or
                ((sample[offset + 2].toInt() and 0xff) shl 8) or
                (sample[offset + 3].toInt() and 0xff)
            offset += 4
            if (nalLength <= 0 || offset + nalLength > sample.size) {
                return startCode + sample
            }
            startCode.forEach(converted::add)
            repeat(nalLength) { converted.add(sample[offset + it]) }
            offset += nalLength
        }
        return if (offset == sample.size && converted.isNotEmpty()) converted.toByteArray() else startCode + sample
    }
}
