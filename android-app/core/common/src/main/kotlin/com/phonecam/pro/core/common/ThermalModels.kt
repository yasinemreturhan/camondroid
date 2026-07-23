package com.phonecam.pro.core.common

enum class ThermalStatus { NONE, LIGHT, MODERATE, SEVERE, CRITICAL, EMERGENCY, SHUTDOWN, UNKNOWN }

enum class ThermalProtectionMode { STANDARD, AGGRESSIVE }

data class ThermalSnapshot(
    val status: ThermalStatus,
    val headroom: Float?,
    val batteryPercent: Int?,
    val charging: Boolean,
    val powerSaveMode: Boolean,
)

data class ThermalDecision(
    val effectiveStatus: ThermalStatus,
    val bitrateScale: Float,
    val maximumFps: Int?,
    val maximumHeight: Int?,
    val disableHeavyFilters: Boolean,
    val stopImmediately: Boolean,
    val stopGracePeriodSeconds: Int?,
    val warning: ThermalWarning?,
)

enum class ThermalWarning { LIGHT_HEATING, QUALITY_REDUCED, SEVERE_HEATING, STOP_IMMINENT, SAFETY_STOP, LOW_BATTERY, CRITICAL_BATTERY }

/** Mandatory protection policy. Callers may choose standard or aggressive, never disabled. */
object ThermalPolicy {
    private const val CRITICAL_GRACE_PERIOD_SECONDS = 30
    private const val LOW_BATTERY_WARNING_PERCENT = 15
    private const val CRITICAL_BATTERY_STOP_PERCENT = 5

    fun evaluate(
        snapshot: ThermalSnapshot,
        mode: ThermalProtectionMode = ThermalProtectionMode.STANDARD,
    ): ThermalDecision {
        val effective = if (mode == ThermalProtectionMode.AGGRESSIVE) {
            snapshot.status.promoteOneLevel()
        } else {
            snapshot.status
        }
        // Charging adds its own heat load on top of encoding; treat an otherwise-unrestricted
        // state as LIGHT for cap purposes only (effectiveStatus keeps reporting the real thermal read).
        val tableStatus = if (snapshot.charging && effective == ThermalStatus.NONE) {
            ThermalStatus.LIGHT
        } else {
            effective
        }
        val base = decisionTable(effective, tableStatus)
        val batteryPercent = snapshot.batteryPercent

        return when {
            batteryPercent != null && batteryPercent <= CRITICAL_BATTERY_STOP_PERCENT -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0f,
                maximumFps = 0,
                maximumHeight = 0,
                disableHeavyFilters = true,
                stopImmediately = true,
                stopGracePeriodSeconds = null,
                warning = ThermalWarning.CRITICAL_BATTERY,
            )
            batteryPercent != null && batteryPercent <= LOW_BATTERY_WARNING_PERCENT && base.warning == null ->
                base.copy(warning = ThermalWarning.LOW_BATTERY)
            else -> base
        }
    }

    private fun decisionTable(effective: ThermalStatus, tableStatus: ThermalStatus): ThermalDecision {
        return when (tableStatus) {
            ThermalStatus.NONE, ThermalStatus.UNKNOWN -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 1f,
                maximumFps = null,
                maximumHeight = null,
                disableHeavyFilters = false,
                stopImmediately = false,
                stopGracePeriodSeconds = null,
                warning = null,
            )
            ThermalStatus.LIGHT -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0.9f,
                maximumFps = null,
                maximumHeight = null,
                disableHeavyFilters = true,
                stopImmediately = false,
                stopGracePeriodSeconds = null,
                warning = ThermalWarning.LIGHT_HEATING,
            )
            ThermalStatus.MODERATE -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0.75f,
                maximumFps = 30,
                maximumHeight = 1440,
                disableHeavyFilters = true,
                stopImmediately = false,
                stopGracePeriodSeconds = null,
                warning = ThermalWarning.QUALITY_REDUCED,
            )
            ThermalStatus.SEVERE -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0.6f,
                maximumFps = 30,
                maximumHeight = 1080,
                disableHeavyFilters = true,
                stopImmediately = false,
                stopGracePeriodSeconds = null,
                warning = ThermalWarning.SEVERE_HEATING,
            )
            ThermalStatus.CRITICAL -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0.4f,
                maximumFps = 24,
                maximumHeight = 720,
                disableHeavyFilters = true,
                stopImmediately = false,
                stopGracePeriodSeconds = CRITICAL_GRACE_PERIOD_SECONDS,
                warning = ThermalWarning.STOP_IMMINENT,
            )
            ThermalStatus.EMERGENCY, ThermalStatus.SHUTDOWN -> ThermalDecision(
                effectiveStatus = effective,
                bitrateScale = 0f,
                maximumFps = 0,
                maximumHeight = 0,
                disableHeavyFilters = true,
                stopImmediately = true,
                stopGracePeriodSeconds = null,
                warning = ThermalWarning.SAFETY_STOP,
            )
        }
    }

    private fun ThermalStatus.promoteOneLevel(): ThermalStatus = when (this) {
        ThermalStatus.NONE -> ThermalStatus.LIGHT
        ThermalStatus.LIGHT -> ThermalStatus.MODERATE
        ThermalStatus.MODERATE -> ThermalStatus.SEVERE
        ThermalStatus.SEVERE -> ThermalStatus.CRITICAL
        ThermalStatus.CRITICAL -> ThermalStatus.EMERGENCY
        ThermalStatus.EMERGENCY -> ThermalStatus.EMERGENCY
        ThermalStatus.SHUTDOWN -> ThermalStatus.SHUTDOWN
        ThermalStatus.UNKNOWN -> ThermalStatus.UNKNOWN
    }
}
