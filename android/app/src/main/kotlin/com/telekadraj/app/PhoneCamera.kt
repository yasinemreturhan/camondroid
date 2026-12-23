package com.telekadraj.app

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Matrix
import android.graphics.Rect
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.params.OutputConfiguration
import android.hardware.camera2.params.SessionConfiguration
import android.os.Build
import android.util.Range
import android.util.Size
import android.view.OrientationEventListener
import android.view.Surface
import org.webrtc.CapturerObserver
import org.webrtc.EglBase
import org.webrtc.SurfaceTextureHelper
import org.webrtc.TextureBufferImpl
import org.webrtc.VideoFrame
import kotlin.math.atan
import kotlin.math.hypot

data class Lens(val id: String, val label: String, val front: Boolean)

/** Camera2 straight into the encoder's texture: no stabilisation or other processing that would queue frames. */
@SuppressLint("MissingPermission")
class Telekadrajera(
    private val context: Context,
    egl: EglBase.Context,
    private val observer: CapturerObserver,
    private val onLost: () -> Unit,
) {
    private val manager = context.getSystemService(CameraManager::class.java)
    private val helper = SurfaceTextureHelper.create("camera", egl, true)
    private val handler = helper.handler
    private val surface = Surface(helper.surfaceTexture)
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var request: CaptureRequest.Builder? = null
    private var generation = 0
    @Volatile private var held = 0 // how the phone is held: 0, 90, 180, 270

    val lenses: List<Lens> = findLenses()
    var lens: Lens? = null; private set
    var zoomRange = 1f..1f; private set
    var lightRange = 0f..0f; private set
    var hasTorch = false; private set
    private var info: CameraCharacteristics? = null
    private var fps = 30
    var zoom = 1f; private set
    var light = 0f; private set
    var torch = false; private set

    private val orientation = object : OrientationEventListener(context) {
        override fun onOrientationChanged(degrees: Int) {
            if (degrees == ORIENTATION_UNKNOWN) return
            val distance = Math.floorMod(degrees - held + 180, 360) - 180
            if (kotlin.math.abs(distance) > 60) held = (degrees + 45) / 90 * 90 % 360
        }
    }

    fun qualities(lens: Lens): List<String> = listOf("1080p30", "1080p60", "720p30", "720p60").filter { supports(lens, it) }.ifEmpty { listOf("720p30") }

    private fun supports(lens: Lens, quality: String): Boolean {
        val (size, fps) = parse(quality)
        val c = manager.getCameraCharacteristics(lens.id)
        val map = c[CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP] ?: return false
        if (size !in map.getOutputSizes(SurfaceTexture::class.java).orEmpty()) return false
        if (fps == 30) return true
        val duration = map.getOutputMinFrameDuration(SurfaceTexture::class.java, size)
        return Range(fps, fps) in c[CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES].orEmpty() && duration in 1..17_000_000
    }

    fun open(lens: Lens, quality: String) = handler.post {
        closeDevice()
        val mine = ++generation
        val (size, rate) = parse(quality)
        val c = manager.getCameraCharacteristics(lens.id)
        val changed = this.lens != lens
        this.lens = lens
        info = c
        fps = rate
        zoomRange = if (Build.VERSION.SDK_INT >= 30) c[CameraCharacteristics.CONTROL_ZOOM_RATIO_RANGE]?.let { it.lower..minOf(it.upper, 10f) } ?: 1f..1f
            else 1f..minOf(c[CameraCharacteristics.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM] ?: 1f, 10f)
        val step = c[CameraCharacteristics.CONTROL_AE_COMPENSATION_STEP]?.toFloat() ?: 0f
        lightRange = c[CameraCharacteristics.CONTROL_AE_COMPENSATION_RANGE]?.let { it.lower * step..it.upper * step } ?: 0f..0f
        hasTorch = c[CameraCharacteristics.FLASH_INFO_AVAILABLE] == true
        if (changed) { zoom = 1f; light = 0f; torch = false }
        helper.setTextureSize(size.width, size.height)
        helper.startListening(::onFrame)
        orientation.enable()
        val lost = { if (mine == generation) { closeDevice(); onLost() } }
        try {
            manager.openCamera(lens.id, object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    if (mine != generation) return camera.close()
                    device = camera
                    configure(camera, mine, lost)
                }
                override fun onDisconnected(camera: CameraDevice) { camera.close(); lost() }
                override fun onError(camera: CameraDevice, error: Int) { camera.close(); lost() }
            }, handler)
        } catch (_: Exception) { lost() }
    }

    private fun configure(camera: CameraDevice, mine: Int, lost: () -> Unit) {
        val r = camera.createCaptureRequest(CameraDevice.TEMPLATE_RECORD).apply { addTarget(surface) }
        request = r
        val c = info!!
        val ranges = c[CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES].orEmpty()
        (ranges.filter { it.upper == fps }.maxByOrNull { it.lower } ?: ranges.filter { it.upper >= fps }.minByOrNull { it.upper } ?: ranges.maxByOrNull { it.upper })
            ?.let { r[CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE] = it }
        fun <T> prefer(key: CaptureRequest.Key<T>, value: T, available: Boolean) { if (available) r[key] = value }
        prefer(CaptureRequest.CONTROL_AF_MODE, CameraMetadata.CONTROL_AF_MODE_CONTINUOUS_VIDEO,
            c[CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES]?.contains(CameraMetadata.CONTROL_AF_MODE_CONTINUOUS_VIDEO) == true)
        prefer(CaptureRequest.CONTROL_VIDEO_STABILIZATION_MODE, CameraMetadata.CONTROL_VIDEO_STABILIZATION_MODE_OFF, true)
        prefer(CaptureRequest.LENS_OPTICAL_STABILIZATION_MODE, CameraMetadata.LENS_OPTICAL_STABILIZATION_MODE_ON,
            c[CameraCharacteristics.LENS_INFO_AVAILABLE_OPTICAL_STABILIZATION]?.contains(CameraMetadata.LENS_OPTICAL_STABILIZATION_MODE_ON) == true)
        prefer(CaptureRequest.NOISE_REDUCTION_MODE, CameraMetadata.NOISE_REDUCTION_MODE_FAST,
            c[CameraCharacteristics.NOISE_REDUCTION_AVAILABLE_NOISE_REDUCTION_MODES]?.contains(CameraMetadata.NOISE_REDUCTION_MODE_FAST) == true)
        prefer(CaptureRequest.EDGE_MODE, CameraMetadata.EDGE_MODE_FAST,
            c[CameraCharacteristics.EDGE_AVAILABLE_EDGE_MODES]?.contains(CameraMetadata.EDGE_MODE_FAST) == true)
        try {
            camera.createCaptureSession(SessionConfiguration(SessionConfiguration.SESSION_REGULAR, listOf(OutputConfiguration(surface)), handler::post,
                object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(s: CameraCaptureSession) { if (mine == generation) { session = s; observer.onCapturerStarted(true); apply() } }
                    override fun onConfigureFailed(s: CameraCaptureSession) = lost()
                }))
        } catch (_: Exception) { lost() }
    }

    fun setZoom(v: Float) = handler.post { zoom = v.coerceIn(zoomRange); apply() }
    fun setLight(v: Float) = handler.post { light = v.coerceIn(lightRange); apply() }
    fun setTorch(v: Boolean) = handler.post { torch = v && hasTorch; apply() }

    private fun apply() {
        val r = request ?: return
        val c = info ?: return
        if (Build.VERSION.SDK_INT >= 30) r[CaptureRequest.CONTROL_ZOOM_RATIO] = zoom
        else c[CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE]?.let {
            val w = (it.width() / zoom / 2).toInt(); val h = (it.height() / zoom / 2).toInt()
            r[CaptureRequest.SCALER_CROP_REGION] = Rect(it.width() / 2 - w, it.height() / 2 - h, it.width() / 2 + w, it.height() / 2 + h)
        }
        val step = c[CameraCharacteristics.CONTROL_AE_COMPENSATION_STEP]?.toFloat() ?: 0f
        if (step > 0) r[CaptureRequest.CONTROL_AE_EXPOSURE_COMPENSATION] = Math.round(light / step)
        r[CaptureRequest.FLASH_MODE] = if (torch) CameraMetadata.FLASH_MODE_TORCH else CameraMetadata.FLASH_MODE_OFF
        runCatching { session?.setRepeatingRequest(r.build(), null, handler) }
    }

    private fun onFrame(frame: VideoFrame) {
        val lens = lens ?: return
        val sensor = info?.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 0
        val buffer = frame.buffer as TextureBufferImpl
        // SurfaceTexture already turned the picture by the sensor angle and mirrored the front camera; undo both.
        val m = Matrix().apply {
            preTranslate(.5f, .5f)
            if (lens.front) preScale(-1f, 1f)
            preRotate(-sensor.toFloat())
            preTranslate(-.5f, -.5f)
        }
        val fixed = VideoFrame(buffer.applyTransformMatrix(m, buffer.width, buffer.height),
            Math.floorMod(sensor + if (lens.front) -held else held, 360), frame.timestampNs)
        observer.onFrameCaptured(fixed)
        fixed.release()
    }

    private fun closeDevice() {
        runCatching { session?.close() }
        runCatching { device?.close() }
        session = null
        device = null
        request = null
    }

    fun release() {
        orientation.disable()
        handler.post { generation++; closeDevice(); surface.release() }
        helper.stopListening()
        helper.dispose()
    }

    private fun findLenses(): List<Lens> {
        class Found(val id: String, val facing: Int?, val angle: Double)
        val found = manager.cameraIdList.mapNotNull { id ->
            val c = runCatching { manager.getCameraCharacteristics(id) }.getOrNull() ?: return@mapNotNull null
            val abilities = c[CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES] ?: return@mapNotNull null
            if (CameraMetadata.REQUEST_AVAILABLE_CAPABILITIES_BACKWARD_COMPATIBLE !in abilities) return@mapNotNull null
            val s = c[CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE]
            val f = c[CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS]?.firstOrNull()
            Found(id, c[CameraCharacteristics.LENS_FACING], if (s == null || f == null) 0.0 else Math.toDegrees(2 * atan(hypot(s.width, s.height) / 2.0 / f)))
        }
        val seen = mutableMapOf<String, Int>()
        return found.groupBy { it.facing }.toSortedMap(compareByDescending { it ?: -1 }).values.flatMap { group ->
            val main = group.first()
            group.map {
                val front = it.facing == CameraMetadata.LENS_FACING_FRONT
                val label = context.getString(when {
                    front -> R.string.front
                    it.facing == CameraMetadata.LENS_FACING_EXTERNAL -> R.string.external
                    main.angle > 0 && it.angle > main.angle * 1.2 -> R.string.wide
                    main.angle > 0 && it.angle > 0 && it.angle < main.angle * .75 -> R.string.tele
                    else -> R.string.back
                })
                val n = seen.merge(label, 1, Int::plus)!!
                Lens(it.id, if (n > 1) "$label $n" else label, front)
            }
        }
    }

    companion object {
        fun parse(quality: String): Pair<Size, Int> {
            val (h, fps) = quality.split("p").map(String::toInt)
            return Size(h * 16 / 9, h) to fps
        }
    }
}
