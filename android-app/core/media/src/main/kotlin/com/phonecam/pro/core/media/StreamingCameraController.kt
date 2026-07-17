package com.phonecam.pro.core.media

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.params.OutputConfiguration
import android.hardware.camera2.params.SessionConfiguration
import android.os.Handler
import android.os.HandlerThread
import android.util.Range
import android.view.Surface
import androidx.annotation.RequiresPermission
import com.phonecam.pro.core.common.VideoProfile
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.util.concurrent.Executor
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** Camera2 record session that targets the MediaCodec input Surface without CPU frame copies. */
class StreamingCameraController(context: Context) {
    private val cameraManager = context.getSystemService(CameraManager::class.java)
    private val cameraThread = HandlerThread("phonecam-stream-camera").apply { start() }
    private val handler = Handler(cameraThread.looper)
    private val executor = Executor { command -> handler.post(command) }
    private val mutex = Mutex()
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var encoderSurface: Surface? = null
    private var activeCameraId: String? = null
    private var activeProfile: VideoProfile? = null
    private var torchEnabled = false

    @SuppressLint("MissingPermission")
    @RequiresPermission(Manifest.permission.CAMERA)
    suspend fun start(cameraId: String, encoderSurface: Surface, profile: VideoProfile) {
        mutex.withLock {
            closeResources()
            val opened = open(cameraId)
            device = opened
            val configured = createSession(opened, encoderSurface)
            session = configured
            this.encoderSurface = encoderSurface
            activeCameraId = cameraId
            activeProfile = profile
            val request = buildRequest(opened, cameraId, encoderSurface, profile)
            configured.setRepeatingRequest(request, null, handler)
        }
    }

    /** Updates torch on the active capture request; returns false when the selected lens has no flash. */
    suspend fun setTorch(enabled: Boolean): Boolean = mutex.withLock {
        val opened = device ?: return@withLock false
        val configured = session ?: return@withLock false
        val cameraId = activeCameraId ?: return@withLock false
        val surface = encoderSurface ?: return@withLock false
        val profile = activeProfile ?: return@withLock false
        val supported = cameraManager.getCameraCharacteristics(cameraId)
            .get(CameraCharacteristics.FLASH_INFO_AVAILABLE) == true
        if (enabled && !supported) return@withLock false

        val previous = torchEnabled
        torchEnabled = enabled
        runCatching {
            configured.setRepeatingRequest(buildRequest(opened, cameraId, surface, profile), null, handler)
        }.fold(
            onSuccess = { true },
            onFailure = {
                torchEnabled = previous
                false
            },
        )
    }

    suspend fun stop() = mutex.withLock { closeResources() }

    fun close() {
        handler.post {
            closeResources()
            cameraThread.quitSafely()
        }
    }

    @SuppressLint("MissingPermission")
    @RequiresPermission(Manifest.permission.CAMERA)
    private suspend fun open(cameraId: String): CameraDevice =
        kotlinx.coroutines.suspendCancellableCoroutine { continuation ->
            cameraManager.openCamera(cameraId, object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    if (continuation.isActive) continuation.resume(camera) else camera.close()
                }

                override fun onDisconnected(camera: CameraDevice) {
                    camera.close()
                    if (continuation.isActive) continuation.resumeWithException(CameraStreamException("Camera disconnected"))
                }

                override fun onError(camera: CameraDevice, error: Int) {
                    camera.close()
                    if (continuation.isActive) continuation.resumeWithException(CameraStreamException("Camera error $error"))
                }
            }, handler)
        }

    private suspend fun createSession(device: CameraDevice, surface: Surface): CameraCaptureSession =
        kotlinx.coroutines.suspendCancellableCoroutine { continuation ->
            device.createCaptureSession(
                SessionConfiguration(
                    SessionConfiguration.SESSION_REGULAR,
                    listOf(OutputConfiguration(surface)),
                    executor,
                    object : CameraCaptureSession.StateCallback() {
                        override fun onConfigured(session: CameraCaptureSession) {
                            if (continuation.isActive) continuation.resume(session) else session.close()
                        }

                        override fun onConfigureFailed(session: CameraCaptureSession) {
                            session.close()
                            if (continuation.isActive) {
                                continuation.resumeWithException(CameraStreamException("Session configuration failed"))
                            }
                        }
                    },
                ),
            )
        }

    private fun selectFpsRange(cameraId: String, fps: Int): Range<Int>? =
        cameraManager.getCameraCharacteristics(cameraId)
            .get(CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES)
            ?.filter { it.contains(fps) }
            ?.minWithOrNull(compareBy<Range<Int>>({ it.upper - it.lower }, { -it.lower }))

    private fun buildRequest(
        opened: CameraDevice,
        cameraId: String,
        surface: Surface,
        profile: VideoProfile,
    ): CaptureRequest = opened.createCaptureRequest(CameraDevice.TEMPLATE_RECORD).apply {
        addTarget(surface)
        set(CaptureRequest.CONTROL_MODE, CaptureRequest.CONTROL_MODE_AUTO)
        set(CaptureRequest.CONTROL_CAPTURE_INTENT, CaptureRequest.CONTROL_CAPTURE_INTENT_VIDEO_RECORD)
        selectFpsRange(cameraId, profile.fps)?.let {
            set(CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE, it)
        }
        val supportsTorch = cameraManager.getCameraCharacteristics(cameraId)
            .get(CameraCharacteristics.FLASH_INFO_AVAILABLE) == true
        if (torchEnabled && supportsTorch) set(CaptureRequest.FLASH_MODE, CaptureRequest.FLASH_MODE_TORCH)
    }.build()

    private fun closeResources() {
        runCatching { session?.stopRepeating() }
        runCatching { session?.abortCaptures() }
        runCatching { session?.close() }
        runCatching { device?.close() }
        session = null
        device = null
        encoderSurface = null
        activeCameraId = null
        activeProfile = null
    }

    private class CameraStreamException(message: String) : Exception(message)
}
