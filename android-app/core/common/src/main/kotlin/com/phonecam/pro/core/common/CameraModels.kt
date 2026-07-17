package com.phonecam.pro.core.common

/** Platform-independent description of a camera exposed by Android Camera2. */
data class CameraDescriptor(
    val id: String,
    val facing: CameraFacing,
    val exposure: CameraExposure,
    val parentLogicalCameraIds: Set<String>,
    val physicalCameraIds: Set<String>,
    val lensLabel: LensLabel,
    val lensLabelEstimated: Boolean,
    val focalLengthsMm: List<Float>,
    val sensorSizeMm: SensorSize?,
    val maxDigitalZoom: Float,
    val outputCapabilities: List<VideoOutputCapability>,
    val fpsRanges: List<FpsRange>,
    val controls: CameraControls,
    val extensions: Set<CameraExtension>,
    val hardwareLevel: HardwareLevel,
    val availability: CameraAvailability,
    val unavailableReason: String? = null,
) {
    val isLogical: Boolean get() = physicalCameraIds.isNotEmpty()
    val isPhysical: Boolean get() = parentLogicalCameraIds.isNotEmpty()
    val isDirectlyExposed: Boolean get() = exposure == CameraExposure.DIRECT
}

enum class CameraFacing { FRONT, BACK, EXTERNAL, UNKNOWN }

enum class CameraExposure { DIRECT, LOGICAL_CHILD_ONLY }

enum class LensLabel(val displayName: String) {
    FRONT("Ön Kamera"),
    MAIN("Ana Kamera"),
    ULTRA_WIDE("Ultra Geniş"),
    TELEPHOTO("Telefoto"),
    MACRO("Makro"),
    DEPTH("Derinlik Kamerası"),
    UNKNOWN("Bilinmeyen Kamera"),
}

data class SensorSize(val widthMm: Float, val heightMm: Float)

data class VideoSize(val width: Int, val height: Int) {
    init {
        require(width > 0 && height > 0)
    }

    val pixels: Long get() = width.toLong() * height
    override fun toString(): String = "${width}×${height}"
}

data class FpsRange(val minimum: Int, val maximum: Int) {
    init {
        require(minimum > 0 && maximum >= minimum)
    }

    fun includes(fps: Int): Boolean = fps in minimum..maximum
}

data class VideoOutputCapability(
    val size: VideoSize,
    val maximumFps: Int?,
)

data class VideoProfile(
    val size: VideoSize,
    val fps: Int,
) {
    val id: String get() = "${size.width}x${size.height}@$fps"
}

data class CameraControls(
    val autoFocus: Boolean,
    val manualFocus: Boolean,
    val manualIso: Boolean,
    val manualShutter: Boolean,
    val opticalStabilization: Boolean,
    val electronicStabilization: Boolean,
    val torch: Boolean,
)

enum class CameraExtension { AUTOMATIC, BOKEH, FACE_RETOUCH, HDR, NIGHT }

enum class HardwareLevel { LEGACY, LIMITED, FULL, LEVEL_3, EXTERNAL, UNKNOWN }

enum class CameraAvailability {
    NOT_PROBED,
    AVAILABLE,
    IN_USE,
    MAX_CAMERAS_IN_USE,
    DISABLED,
    DISCONNECTED,
    NOT_EXPOSED,
    ERROR,
}

data class LensMetadata(
    val facing: CameraFacing,
    val focalLengthsMm: List<Float>,
    val sensorSize: SensorSize?,
    val supportsDepthOutput: Boolean,
)

data class LensEstimate(
    val label: LensLabel,
    val estimated: Boolean,
    val horizontalFieldOfViewDegrees: Float?,
)
