package com.phonecam.pro.core.common

import org.junit.Assert.assertEquals
import org.junit.Test

class VideoProfileResolverTest {
    @Test
    fun `only requested mvp sizes with thirty fps are returned`() {
        val camera = descriptor(
            outputs = listOf(
                VideoOutputCapability(VideoSize(640, 480), 60),
                VideoOutputCapability(VideoSize(1280, 720), 30),
                VideoOutputCapability(VideoSize(1920, 1080), 29),
            ),
            ranges = listOf(FpsRange(15, 30)),
        )

        assertEquals(listOf("1280x720@30"), VideoProfileResolver.resolveMvpProfiles(camera).map { it.id })
    }

    private fun descriptor(
        outputs: List<VideoOutputCapability>,
        ranges: List<FpsRange>,
    ) = CameraDescriptor(
        id = "test",
        facing = CameraFacing.BACK,
        exposure = CameraExposure.DIRECT,
        parentLogicalCameraIds = emptySet(),
        physicalCameraIds = emptySet(),
        lensLabel = LensLabel.MAIN,
        lensLabelEstimated = true,
        focalLengthsMm = listOf(4f),
        sensorSizeMm = SensorSize(6f, 4f),
        maxDigitalZoom = 4f,
        outputCapabilities = outputs,
        fpsRanges = ranges,
        controls = CameraControls(false, false, false, false, false, false, false),
        extensions = emptySet(),
        hardwareLevel = HardwareLevel.FULL,
        availability = CameraAvailability.AVAILABLE,
    )
}
