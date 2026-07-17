package com.phonecam.pro.core.media

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraAccessException
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraExtensionCharacteristics
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import androidx.annotation.RequiresPermission
import com.phonecam.pro.core.common.CameraAvailability
import com.phonecam.pro.core.common.CameraControls
import com.phonecam.pro.core.common.CameraDescriptor
import com.phonecam.pro.core.common.CameraExposure
import com.phonecam.pro.core.common.CameraExtension
import com.phonecam.pro.core.common.CameraFacing
import com.phonecam.pro.core.common.FpsRange
import com.phonecam.pro.core.common.HardwareLevel
import com.phonecam.pro.core.common.LensClassifier
import com.phonecam.pro.core.common.LensMetadata
import com.phonecam.pro.core.common.SensorSize
import com.phonecam.pro.core.common.VideoOutputCapability
import com.phonecam.pro.core.common.VideoSize
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.coroutines.resume
import kotlin.math.roundToInt

/** Reads Camera2 metadata and probes whether directly exposed IDs can actually open. */
class AndroidCameraCatalog(context: Context) : AutoCloseable {
    private val cameraManager = context.getSystemService(CameraManager::class.java)
    private val probeThread = HandlerThread("phonecam-camera-probe").apply { start() }
    private val probeHandler = Handler(probeThread.looper)

    @RequiresPermission(Manifest.permission.CAMERA)
    suspend fun discover(probeOpenability: Boolean = true): List<CameraDescriptor> {
        val directIds = withContext(Dispatchers.Default) { cameraManager.cameraIdList.toSet() }
        val directCharacteristics = directIds.associateWithNotNull { cameraId ->
            runCatching { cameraManager.getCameraCharacteristics(cameraId) }.getOrNull()
        }

        val childToParents = buildMap<String, MutableSet<String>> {
            directCharacteristics.forEach { (cameraId, characteristics) ->
                characteristics.physicalCameraIds.forEach { physicalId ->
                    getOrPut(physicalId) { mutableSetOf() }.add(cameraId)
                }
            }
        }
        val allIds = directIds + childToParents.keys

        return allIds.map { cameraId ->
            val isDirect = cameraId in directIds
            val characteristics = directCharacteristics[cameraId]
                ?: runCatching { cameraManager.getCameraCharacteristics(cameraId) }.getOrNull()
            val availability = when {
                !isDirect -> CameraAvailability.NOT_EXPOSED
                characteristics == null -> CameraAvailability.ERROR
                probeOpenability -> probe(cameraId)
                else -> CameraAvailability.NOT_PROBED
            }
            if (characteristics == null) {
                failedDescriptor(cameraId, isDirect, childToParents[cameraId].orEmpty(), availability)
            } else {
                parseDescriptor(
                    cameraId = cameraId,
                    characteristics = characteristics,
                    exposure = if (isDirect) CameraExposure.DIRECT else CameraExposure.LOGICAL_CHILD_ONLY,
                    parents = childToParents[cameraId].orEmpty(),
                    availability = availability,
                )
            }
        }.sortedWith(compareBy<CameraDescriptor>({ it.facing.ordinal }, { it.id }))
    }

    private fun parseDescriptor(
        cameraId: String,
        characteristics: CameraCharacteristics,
        exposure: CameraExposure,
        parents: Set<String>,
        availability: CameraAvailability,
    ): CameraDescriptor {
        val capabilities = characteristics.get(CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES)
            ?.toSet().orEmpty()
        val facing = characteristics.get(CameraCharacteristics.LENS_FACING).toFacing()
        val focalLengths = characteristics.get(CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS)
            ?.toList().orEmpty()
        val sensorSize = characteristics.get(CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE)
            ?.let { SensorSize(it.width, it.height) }
        val estimate = LensClassifier.classify(
            LensMetadata(
                facing = facing,
                focalLengthsMm = focalLengths,
                sensorSize = sensorSize,
                supportsDepthOutput = CameraMetadata.REQUEST_AVAILABLE_CAPABILITIES_DEPTH_OUTPUT in capabilities,
            ),
        )
        val streamMap = characteristics.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)
        val outputCapabilities = streamMap?.getOutputSizes(SurfaceTexture::class.java)
            ?.map { size ->
                val minimumFrameDuration = runCatching {
                    streamMap.getOutputMinFrameDuration(SurfaceTexture::class.java, size)
                }.getOrDefault(0L)
                val maximumFps = minimumFrameDuration.takeIf { it > 0L }
                    // Camera HAL durations are integer nanoseconds; rounding avoids 16,666,667 ns
                    // being misclassified as 59 FPS when the device also advertises a 60 FPS range.
                    ?.let { (1_000_000_000.0 / it).roundToInt() }
                VideoOutputCapability(VideoSize(size.width, size.height), maximumFps)
            }
            ?.distinctBy { it.size }
            ?.sortedBy { it.size.pixels }
            .orEmpty()
        val fpsRanges = characteristics.get(CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES)
            ?.map { FpsRange(it.lower, it.upper) }
            ?.distinct()
            ?.sortedWith(compareBy({ it.maximum }, { it.minimum }))
            .orEmpty()

        val manualSensor = CameraMetadata.REQUEST_AVAILABLE_CAPABILITIES_MANUAL_SENSOR in capabilities
        val autoFocusModes = characteristics.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES)
            ?: intArrayOf()
        val oisModes = characteristics.get(CameraCharacteristics.LENS_INFO_AVAILABLE_OPTICAL_STABILIZATION)
            ?: intArrayOf()
        val eisModes = characteristics.get(CameraCharacteristics.CONTROL_AVAILABLE_VIDEO_STABILIZATION_MODES)
            ?: intArrayOf()
        val zoomRatio = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            characteristics.get(CameraCharacteristics.CONTROL_ZOOM_RATIO_RANGE)?.upper
        } else {
            null
        }
        val maxZoom = zoomRatio
            ?: characteristics.get(CameraCharacteristics.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM)
            ?: 1f

        return CameraDescriptor(
            id = cameraId,
            facing = facing,
            exposure = exposure,
            parentLogicalCameraIds = parents,
            physicalCameraIds = characteristics.physicalCameraIds,
            lensLabel = estimate.label,
            lensLabelEstimated = estimate.estimated,
            focalLengthsMm = focalLengths,
            sensorSizeMm = sensorSize,
            maxDigitalZoom = maxZoom,
            outputCapabilities = outputCapabilities,
            fpsRanges = fpsRanges,
            controls = CameraControls(
                autoFocus = autoFocusModes.any { it != CameraMetadata.CONTROL_AF_MODE_OFF },
                manualFocus = (characteristics.get(CameraCharacteristics.LENS_INFO_MINIMUM_FOCUS_DISTANCE) ?: 0f) > 0f,
                manualIso = manualSensor && characteristics.get(CameraCharacteristics.SENSOR_INFO_SENSITIVITY_RANGE) != null,
                manualShutter = manualSensor && characteristics.get(CameraCharacteristics.SENSOR_INFO_EXPOSURE_TIME_RANGE) != null,
                opticalStabilization = CameraMetadata.LENS_OPTICAL_STABILIZATION_MODE_ON in oisModes,
                electronicStabilization = CameraMetadata.CONTROL_VIDEO_STABILIZATION_MODE_ON in eisModes,
                torch = characteristics.get(CameraCharacteristics.FLASH_INFO_AVAILABLE) == true,
            ),
            extensions = extensionsFor(cameraId, exposure),
            hardwareLevel = characteristics.get(CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL).toHardwareLevel(),
            availability = availability,
            unavailableReason = unavailableReason(exposure, availability),
        )
    }

    private fun extensionsFor(cameraId: String, exposure: CameraExposure): Set<CameraExtension> {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S || exposure != CameraExposure.DIRECT) return emptySet()
        return runCatching {
            cameraManager.getCameraExtensionCharacteristics(cameraId).supportedExtensions.mapNotNull { extension ->
                when (extension) {
                    CameraExtensionCharacteristics.EXTENSION_AUTOMATIC -> CameraExtension.AUTOMATIC
                    CameraExtensionCharacteristics.EXTENSION_BOKEH -> CameraExtension.BOKEH
                    CameraExtensionCharacteristics.EXTENSION_FACE_RETOUCH -> CameraExtension.FACE_RETOUCH
                    CameraExtensionCharacteristics.EXTENSION_HDR -> CameraExtension.HDR
                    CameraExtensionCharacteristics.EXTENSION_NIGHT -> CameraExtension.NIGHT
                    else -> null
                }
            }.toSet()
        }.getOrDefault(emptySet())
    }

    @SuppressLint("MissingPermission")
    private suspend fun probe(cameraId: String): CameraAvailability =
        withTimeoutOrNull(PROBE_TIMEOUT_MILLIS) {
            kotlinx.coroutines.suspendCancellableCoroutine { continuation ->
                val completed = AtomicBoolean(false)
                val opened = AtomicBoolean(false)
                fun complete(result: CameraAvailability, camera: CameraDevice? = null) {
                    camera?.close()
                    if (completed.compareAndSet(false, true) && continuation.isActive) {
                        continuation.resume(result)
                    }
                }

                try {
                    cameraManager.openCamera(cameraId, object : CameraDevice.StateCallback() {
                        override fun onOpened(camera: CameraDevice) {
                            opened.set(true)
                            camera.close()
                        }

                        override fun onClosed(camera: CameraDevice) {
                            if (opened.get()) complete(CameraAvailability.AVAILABLE)
                        }

                        override fun onDisconnected(camera: CameraDevice) =
                            complete(CameraAvailability.DISCONNECTED, camera)

                        override fun onError(camera: CameraDevice, error: Int) =
                            complete(error.toAvailability(), camera)
                    }, probeHandler)
                } catch (_: SecurityException) {
                    complete(CameraAvailability.DISABLED)
                } catch (_: CameraAccessException) {
                    complete(CameraAvailability.ERROR)
                } catch (_: IllegalArgumentException) {
                    complete(CameraAvailability.NOT_EXPOSED)
                }
            }
        } ?: CameraAvailability.ERROR

    private fun failedDescriptor(
        cameraId: String,
        isDirect: Boolean,
        parents: Set<String>,
        availability: CameraAvailability,
    ) = CameraDescriptor(
        id = cameraId,
        facing = CameraFacing.UNKNOWN,
        exposure = if (isDirect) CameraExposure.DIRECT else CameraExposure.LOGICAL_CHILD_ONLY,
        parentLogicalCameraIds = parents,
        physicalCameraIds = emptySet(),
        lensLabel = com.phonecam.pro.core.common.LensLabel.UNKNOWN,
        lensLabelEstimated = false,
        focalLengthsMm = emptyList(),
        sensorSizeMm = null,
        maxDigitalZoom = 1f,
        outputCapabilities = emptyList(),
        fpsRanges = emptyList(),
        controls = CameraControls(false, false, false, false, false, false, false),
        extensions = emptySet(),
        hardwareLevel = HardwareLevel.UNKNOWN,
        availability = availability,
        unavailableReason = unavailableReason(
            if (isDirect) CameraExposure.DIRECT else CameraExposure.LOGICAL_CHILD_ONLY,
            availability,
        ),
    )

    override fun close() {
        probeThread.quitSafely()
    }

    private fun unavailableReason(exposure: CameraExposure, availability: CameraAvailability): String? = when {
        exposure == CameraExposure.LOGICAL_CHILD_ONLY ->
            "Bu lens telefon üreticisi tarafından üçüncü taraf uygulamalara ayrı kamera olarak sunulmuyor."
        availability == CameraAvailability.IN_USE -> "Kamera başka bir uygulama tarafından kullanılıyor."
        availability == CameraAvailability.MAX_CAMERAS_IN_USE -> "Cihaz aynı anda daha fazla kamera açamıyor."
        availability == CameraAvailability.DISABLED -> "Kamera sistem veya güvenlik ilkesi tarafından devre dışı."
        availability == CameraAvailability.DISCONNECTED -> "Kamera bağlantısı kesildi."
        availability == CameraAvailability.ERROR -> "Kamera açılabilirliği doğrulanamadı."
        else -> null
    }

    private inline fun <K, V : Any> Iterable<K>.associateWithNotNull(transform: (K) -> V?): Map<K, V> =
        buildMap { for (key in this@associateWithNotNull) transform(key)?.let { put(key, it) } }

    private fun Int?.toFacing(): CameraFacing = when (this) {
        CameraCharacteristics.LENS_FACING_FRONT -> CameraFacing.FRONT
        CameraCharacteristics.LENS_FACING_BACK -> CameraFacing.BACK
        CameraCharacteristics.LENS_FACING_EXTERNAL -> CameraFacing.EXTERNAL
        else -> CameraFacing.UNKNOWN
    }

    private fun Int?.toHardwareLevel(): HardwareLevel = when (this) {
        CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL_LEGACY -> HardwareLevel.LEGACY
        CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL_LIMITED -> HardwareLevel.LIMITED
        CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL_FULL -> HardwareLevel.FULL
        CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL_3 -> HardwareLevel.LEVEL_3
        CameraCharacteristics.INFO_SUPPORTED_HARDWARE_LEVEL_EXTERNAL -> HardwareLevel.EXTERNAL
        else -> HardwareLevel.UNKNOWN
    }

    private fun Int.toAvailability(): CameraAvailability = when (this) {
        CameraDevice.StateCallback.ERROR_CAMERA_IN_USE -> CameraAvailability.IN_USE
        CameraDevice.StateCallback.ERROR_MAX_CAMERAS_IN_USE -> CameraAvailability.MAX_CAMERAS_IN_USE
        CameraDevice.StateCallback.ERROR_CAMERA_DISABLED -> CameraAvailability.DISABLED
        CameraDevice.StateCallback.ERROR_CAMERA_DEVICE,
        CameraDevice.StateCallback.ERROR_CAMERA_SERVICE,
        -> CameraAvailability.ERROR
        else -> CameraAvailability.ERROR
    }

    private companion object {
        const val PROBE_TIMEOUT_MILLIS = 2_500L
    }
}
