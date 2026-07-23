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

    @Test
    fun `low battery warns without stopping`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.NONE, batteryPercent = 15))

        assertEquals(ThermalWarning.LOW_BATTERY, decision.warning)
        assertFalse(decision.stopImmediately)
    }

    @Test
    fun `low battery does not override a more specific thermal warning`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.SEVERE, batteryPercent = 15))

        assertEquals(ThermalWarning.SEVERE_HEATING, decision.warning)
    }

    @Test
    fun `critical battery forces an immediate stop`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.NONE, batteryPercent = 5))

        assertTrue(decision.stopImmediately)
        assertEquals(ThermalWarning.CRITICAL_BATTERY, decision.warning)
        assertEquals(0f, decision.bitrateScale)
    }

    @Test
    fun `critical battery overrides an already elevated thermal status`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.MODERATE, batteryPercent = 3))

        assertTrue(decision.stopImmediately)
        assertEquals(ThermalWarning.CRITICAL_BATTERY, decision.warning)
    }

    @Test
    fun `charging nudges an unrestricted status to light caps`() {
        val decision = ThermalPolicy.evaluate(snapshot(ThermalStatus.NONE, charging = true))

        assertEquals(ThermalStatus.NONE, decision.effectiveStatus)
        assertEquals(0.9f, decision.bitrateScale)
        assertEquals(ThermalWarning.LIGHT_HEATING, decision.warning)
    }

    private fun snapshot(
        status: ThermalStatus,
        batteryPercent: Int? = 80,
        charging: Boolean = false,
    ) = ThermalSnapshot(
        status = status,
        headroom = null,
        batteryPercent = batteryPercent,
        charging = charging,
        powerSaveMode = false,
    )
}
