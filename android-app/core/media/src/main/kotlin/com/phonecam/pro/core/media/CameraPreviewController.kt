package com.phonecam.pro.core.media

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraAccessException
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
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

sealed interface PreviewState {
    data object Idle : PreviewState
    data class Starting(val cameraId: String) : PreviewState
    data class Switching(val fromCameraId: String, val toCameraId: String) : PreviewState
    data class Streaming(val cameraId: String, val profile: VideoProfile) : PreviewState
    data class Error(val cameraId: String?, val userMessage: String, val technicalCause: String) : PreviewState
}

/** Owns one Camera2 preview session and closes every resource during switch or failure. */
class CameraPreviewController(context: Context) {
    private val cameraManager = context.getSystemService(CameraManager::class.java)
    private val cameraThread = HandlerThread("phonecam-camera-preview").apply { start() }
    private val cameraHandler = Handler(cameraThread.looper)
    private val cameraExecutor = java.util.concurrent.Executor { command -> cameraHandler.post(command) }
    private val operationMutex = Mutex()
    private val _state = MutableStateFlow<PreviewState>(PreviewState.Idle)

    private var cameraDevice: CameraDevice? = null
    private var captureSession: CameraCaptureSession? = null
    private var previewSurface: Surface? = null
    private var currentCameraId: String? = null

    val state: StateFlow<PreviewState> = _state.asStateFlow()

    @SuppressLint("MissingPermission")
    @RequiresPermission(Manifest.permission.CAMERA)
    suspend fun start(cameraId: String, surfaceTexture: SurfaceTexture, profile: VideoProfile) {
        operationMutex.withLock {
            val previousCameraId = currentCameraId
            _state.value = if (previousCameraId != null && previousCameraId != cameraId) {
                PreviewState.Switching(previousCameraId, cameraId)
            } else {
                PreviewState.Starting(cameraId)
            }

            closeResources()
            try {
                surfaceTexture.setDefaultBufferSize(profile.size.width, profile.size.height)
                val surface = Surface(surfaceTexture)
                previewSurface = surface
                val device = openCamera(cameraId)
                cameraDevice = device
                currentCameraId = cameraId
                val session = createSession(device, surface)
                captureSession = session

                val request = device.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                    addTarget(surface)
                    set(CaptureRequest.CONTROL_MODE, CaptureRequest.CONTROL_MODE_AUTO)
                    set(CaptureRequest.CONTROL_CAPTURE_INTENT, CaptureRequest.CONTROL_CAPTURE_INTENT_PREVIEW)
                    selectThirtyFpsRange(cameraId)?.let {
                        set(CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE, it)
                    }
                }.build()
                session.setRepeatingRequest(request, null, cameraHandler)
                _state.value = PreviewState.Streaming(cameraId, profile)
            } catch (throwable: Throwable) {
                closeResources()
                _state.value = PreviewState.Error(
                    cameraId = cameraId,
                    userMessage = throwable.toUserMessage(),
                    technicalCause = throwable::class.java.simpleName,
                )
            }
        }
    }

    suspend fun stop() {
        operationMutex.withLock {
            closeResources()
            _state.value = PreviewState.Idle
        }
    }

    fun shutdown() {
        cameraHandler.post {
            closeResources()
            _state.value = PreviewState.Idle
            cameraThread.quitSafely()
        }
    }

    @SuppressLint("MissingPermission")
    @RequiresPermission(Manifest.permission.CAMERA)
    private suspend fun openCamera(cameraId: String): CameraDevice =
        kotlinx.coroutines.suspendCancellableCoroutine { continuation ->
            try {
                cameraManager.openCamera(cameraId, object : CameraDevice.StateCallback() {
                    override fun onOpened(camera: CameraDevice) {
                        if (continuation.isActive) continuation.resume(camera) else camera.close()
                    }

                    override fun onDisconnected(camera: CameraDevice) {
                        camera.close()
                        if (continuation.isActive) {
                            continuation.resumeWithException(CameraDisconnectedException())
                        } else {
                            _state.value = PreviewState.Error(
                                cameraId,
                                "Kamera bağlantısı kesildi.",
                                "CameraDisconnected",
                            )
                        }
                    }

                    override fun onError(camera: CameraDevice, error: Int) {
                        camera.close()
                        if (continuation.isActive) {
                            continuation.resumeWithException(CameraOpenException(error))
                        } else {
                            _state.value = PreviewState.Error(
                                cameraId,
                                CameraOpenException(error).toUserMessage(),
                                "CameraError:$error",
                            )
                        }
                    }
                }, cameraHandler)
            } catch (throwable: Throwable) {
                continuation.resumeWithException(throwable)
            }
        }

    private suspend fun createSession(
        device: CameraDevice,
        surface: Surface,
    ): CameraCaptureSession = kotlinx.coroutines.suspendCancellableCoroutine { continuation ->
        try {
            device.createCaptureSession(
                SessionConfiguration(
                    SessionConfiguration.SESSION_REGULAR,
                    listOf(OutputConfiguration(surface)),
                    cameraExecutor,
                object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(session: CameraCaptureSession) {
                        if (continuation.isActive) continuation.resume(session) else session.close()
                    }

                    override fun onConfigureFailed(session: CameraCaptureSession) {
                        session.close()
                        if (continuation.isActive) {
                            continuation.resumeWithException(CameraSessionException())
                        }
                    }
                },
                ),
            )
        } catch (throwable: Throwable) {
            continuation.resumeWithException(throwable)
        }
    }

    private fun selectThirtyFpsRange(cameraId: String): Range<Int>? =
        cameraManager.getCameraCharacteristics(cameraId)
            .get(CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES)
            ?.filter { it.contains(TARGET_FPS) }
            ?.minWithOrNull(compareBy<Range<Int>>({ it.upper - it.lower }, { -it.lower }))

    private fun closeResources() {
        runCatching { captureSession?.stopRepeating() }
        runCatching { captureSession?.abortCaptures() }
        runCatching { captureSession?.close() }
        runCatching { cameraDevice?.close() }
        runCatching { previewSurface?.release() }
        captureSession = null
        cameraDevice = null
        previewSurface = null
        currentCameraId = null
    }

    private fun Throwable.toUserMessage(): String = when (this) {
        is SecurityException -> "Kamera izni kaldırıldı."
        is CameraOpenException -> when (errorCode) {
            CameraDevice.StateCallback.ERROR_CAMERA_IN_USE -> "Kamera başka bir uygulama tarafından kullanılıyor."
            CameraDevice.StateCallback.ERROR_MAX_CAMERAS_IN_USE -> "Cihaz aynı anda daha fazla kamera açamıyor."
            CameraDevice.StateCallback.ERROR_CAMERA_DISABLED -> "Kamera sistem ilkesi tarafından devre dışı."
            else -> "Kamera açılamadı."
        }
        is CameraAccessException -> "Android kamera servisine erişilemiyor."
        is CameraSessionException -> "Seçilen çözünürlükle önizleme oturumu kurulamadı."
        is CameraDisconnectedException -> "Kamera bağlantısı kesildi."
        else -> "Kamera önizlemesi başlatılamadı."
    }

    private class CameraOpenException(val errorCode: Int) : Exception("Camera open error: $errorCode")
    private class CameraSessionException : Exception("Camera session configuration failed")
    private class CameraDisconnectedException : Exception("Camera disconnected")

    private companion object {
        const val TARGET_FPS = 30
    }
}
