package com.phonecam.pro.core.common

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LensClassifierTest {
    @Test
    fun `front camera is not presented as an optical estimate`() {
        val estimate = LensClassifier.classify(
            LensMetadata(CameraFacing.FRONT, listOf(2.8f), SensorSize(4.8f, 3.6f), false),
        )

        assertEquals(LensLabel.FRONT, estimate.label)
        assertFalse(estimate.estimated)
    }

    @Test
    fun `wide field of view is labelled as estimated ultra wide`() {
        val estimate = LensClassifier.classify(
            LensMetadata(CameraFacing.BACK, listOf(1.8f), SensorSize(5.8f, 4.3f), false),
        )

        assertEquals(LensLabel.ULTRA_WIDE, estimate.label)
        assertTrue(estimate.estimated)
    }

    @Test
    fun `missing optical metadata stays unknown instead of guessing macro`() {
        val estimate = LensClassifier.classify(
            LensMetadata(CameraFacing.BACK, emptyList(), null, false),
        )

        assertEquals(LensLabel.UNKNOWN, estimate.label)
        assertFalse(estimate.estimated)
    }
}
