package com.phonecam.pro.core.media

import android.Manifest
import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import android.media.audiofx.AudioEffect
import android.media.audiofx.AcousticEchoCanceler
import android.media.audiofx.AutomaticGainControl
import android.media.audiofx.NoiseSuppressor
import androidx.annotation.RequiresPermission
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.isActive

data class PcmAudioFrame(val pcm16LittleEndian: ByteArray, val timestampUs: Long)

/** Captures 20 ms mono PCM frames and enables platform voice effects when available. */
class PcmAudioCapture {
    @SuppressLint("MissingPermission")
    @RequiresPermission(Manifest.permission.RECORD_AUDIO)
    suspend fun capture(onFrame: (PcmAudioFrame) -> Unit) {
        val minimumBuffer = AudioRecord.getMinBufferSize(SAMPLE_RATE_HZ, CHANNEL_MASK, ENCODING)
        check(minimumBuffer > 0) { "AudioRecord buffer size is unavailable" }
        val record = AudioRecord.Builder()
            .setAudioSource(MediaRecorder.AudioSource.VOICE_COMMUNICATION)
            .setAudioFormat(
                AudioFormat.Builder()
                    .setEncoding(ENCODING)
                    .setSampleRate(SAMPLE_RATE_HZ)
                    .setChannelMask(CHANNEL_MASK)
                    .build(),
            )
            .setBufferSizeInBytes(maxOf(minimumBuffer, FRAME_BYTES * 4))
            .build()
        check(record.state == AudioRecord.STATE_INITIALIZED) { "Telefon mikrofonu başlatılamadı" }

        val effects = mutableListOf<AudioEffect>()
        if (AcousticEchoCanceler.isAvailable()) {
            AcousticEchoCanceler.create(record.audioSessionId)?.let(effects::add)
        }
        if (NoiseSuppressor.isAvailable()) {
            NoiseSuppressor.create(record.audioSessionId)?.let(effects::add)
        }
        if (AutomaticGainControl.isAvailable()) {
            AutomaticGainControl.create(record.audioSessionId)?.let(effects::add)
        }
        effects.forEach { effect -> runCatching { effect.enabled = true } }
        val buffer = ByteArray(FRAME_BYTES)
        try {
            record.startRecording()
            check(record.recordingState == AudioRecord.RECORDSTATE_RECORDING) { "Mikrofon kaydı başlayamadı" }
            while (currentCoroutineContext().isActive) {
                val bytesRead = record.read(buffer, 0, buffer.size, AudioRecord.READ_BLOCKING)
                if (bytesRead > 0) {
                    onFrame(PcmAudioFrame(buffer.copyOf(bytesRead), System.nanoTime() / 1_000L))
                } else if (bytesRead < 0) {
                    error("AudioRecord read failed: $bytesRead")
                }
            }
        } finally {
            runCatching { if (record.recordingState == AudioRecord.RECORDSTATE_RECORDING) record.stop() }
            effects.forEach { effect -> runCatching { effect.release() } }
            record.release()
        }
    }

    companion object {
        const val SAMPLE_RATE_HZ = 48_000
        const val CHANNEL_COUNT = 1
        const val BITS_PER_SAMPLE = 16
        private const val FRAME_DURATION_MILLIS = 20
        private const val SAMPLES_PER_FRAME = SAMPLE_RATE_HZ * FRAME_DURATION_MILLIS / 1_000
        private const val FRAME_BYTES = SAMPLES_PER_FRAME * (BITS_PER_SAMPLE / 8)
        private const val CHANNEL_MASK = AudioFormat.CHANNEL_IN_MONO
        private const val ENCODING = AudioFormat.ENCODING_PCM_16BIT
    }
}
