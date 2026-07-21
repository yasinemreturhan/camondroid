package com.phonecam.pro.service.streaming

import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat
import com.phonecam.pro.core.common.VideoProfile

object StreamingServiceContract {
    fun start(
        context: Context,
        cameraId: String,
        profile: VideoProfile,
        fallbackProfile: VideoProfile?,
        allowedCameraIds: List<String>,
        microphoneEnabled: Boolean,
        bitrateKbps: Int = defaultBitrate(profile),
        useWebRtc: Boolean = false,
    ) {
        val intent = Intent(context, CameraStreamingService::class.java).apply {
            action = CameraStreamingService.ACTION_START
            putExtra(CameraStreamingService.EXTRA_CAMERA_ID, cameraId)
            putExtra(CameraStreamingService.EXTRA_WIDTH, profile.size.width)
            putExtra(CameraStreamingService.EXTRA_HEIGHT, profile.size.height)
            putExtra(CameraStreamingService.EXTRA_FPS, profile.fps)
            putExtra(CameraStreamingService.EXTRA_BITRATE_KBPS, bitrateKbps)
            putExtra(CameraStreamingService.EXTRA_MICROPHONE_ENABLED, microphoneEnabled)
            putExtra(CameraStreamingService.EXTRA_USE_WEBRTC, useWebRtc)
            putStringArrayListExtra(
                CameraStreamingService.EXTRA_ALLOWED_CAMERA_IDS,
                ArrayList(allowedCameraIds.distinct()),
            )
            fallbackProfile?.let {
                putExtra(CameraStreamingService.EXTRA_FALLBACK_WIDTH, it.size.width)
                putExtra(CameraStreamingService.EXTRA_FALLBACK_HEIGHT, it.size.height)
                putExtra(CameraStreamingService.EXTRA_FALLBACK_FPS, it.fps)
            }
        }
        ContextCompat.startForegroundService(context, intent)
    }

    fun stop(context: Context) {
        context.startService(Intent(context, CameraStreamingService::class.java).apply {
            action = CameraStreamingService.ACTION_STOP
        })
    }

    private fun defaultBitrate(profile: VideoProfile): Int = when {
        profile.size.height >= 1080 && profile.fps >= 60 -> 10_000
        profile.fps >= 60 -> 6_000
        profile.size.height >= 1080 -> 6_000
        else -> 3_000
    }
}
