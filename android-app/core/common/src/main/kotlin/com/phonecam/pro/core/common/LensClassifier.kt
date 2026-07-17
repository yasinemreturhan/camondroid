package com.phonecam.pro.core.common

import kotlin.math.PI
import kotlin.math.atan

/** Conservative lens label estimator; it never claims macro capability from metadata alone. */
object LensClassifier {
    private const val ULTRA_WIDE_MIN_HORIZONTAL_FOV_DEGREES = 80f
    private const val TELEPHOTO_MAX_HORIZONTAL_FOV_DEGREES = 45f

    fun classify(metadata: LensMetadata): LensEstimate {
        if (metadata.facing == CameraFacing.FRONT) {
            return LensEstimate(LensLabel.FRONT, estimated = false, horizontalFieldOfViewDegrees = null)
        }

        if (metadata.supportsDepthOutput && metadata.focalLengthsMm.isEmpty()) {
            return LensEstimate(LensLabel.DEPTH, estimated = false, horizontalFieldOfViewDegrees = null)
        }

        if (metadata.facing != CameraFacing.BACK) {
            return LensEstimate(LensLabel.UNKNOWN, estimated = false, horizontalFieldOfViewDegrees = null)
        }

        val sensorWidth = metadata.sensorSize?.widthMm
        val focalLength = metadata.focalLengthsMm.minOrNull()
        if (sensorWidth == null || sensorWidth <= 0f || focalLength == null || focalLength <= 0f) {
            return LensEstimate(LensLabel.UNKNOWN, estimated = false, horizontalFieldOfViewDegrees = null)
        }

        val horizontalFov = (2.0 * atan(sensorWidth / (2.0 * focalLength)) * 180.0 / PI).toFloat()
        val label = when {
            horizontalFov >= ULTRA_WIDE_MIN_HORIZONTAL_FOV_DEGREES -> LensLabel.ULTRA_WIDE
            horizontalFov <= TELEPHOTO_MAX_HORIZONTAL_FOV_DEGREES -> LensLabel.TELEPHOTO
            else -> LensLabel.MAIN
        }
        return LensEstimate(label, estimated = true, horizontalFieldOfViewDegrees = horizontalFov)
    }
}
