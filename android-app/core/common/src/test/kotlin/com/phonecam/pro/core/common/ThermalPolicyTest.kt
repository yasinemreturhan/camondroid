package com.phonecam.pro.core.common

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ThermalPolicyTest {
    @Test
    fun `moderate caps high frame rate without stopping`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.MODERATE))

        assertEquals(30, decision.maximumFps)
        assertEquals(1440, decision.maximumHeight)
        assertFalse(decision.stopImmediately)
    }

    @Test
    fun `critical requests low profile and a grace period`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.CRITICAL))

        assertEquals(720, decision.maximumHeight)
        assertEquals(24, decision.maximumFps)
        assertEquals(30, decision.stopGracePeriodSeconds)
    }

    @Test
    fun `emergency is a mandatory immediate stop`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.EMERGENCY))

        assertTrue(decision.stopImmediately)
        assertEquals(ThermalWarning.SAFETY_STOP, decision.warning)
    }

    @Test
    fun `aggressive promotes severe to critical`() {
        val decision = ThermalPolicy.evaluate(
            snapshot(ThermalStatus.SEVERE),
            ThermalProtectionMode.AGGRESSIVE,
        )

        assertEquals(ThermalStatus.CRITICAL, decision.effectiveStatus)
        assertEquals(720, decision.maximumHeight)
    }

    private fun snapshot(status: ThermalStatus) = ThermalSnapshot(
        status = status,
        headroom = null,
        batteryPercent = 80,
        charging = false,
        powerSaveMode = false,
    )
}
