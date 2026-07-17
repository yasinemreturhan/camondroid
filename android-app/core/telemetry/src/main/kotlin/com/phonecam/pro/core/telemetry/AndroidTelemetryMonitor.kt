package com.phonecam.pro.core.telemetry

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import android.os.SystemClock
import com.phonecam.pro.core.common.ThermalSnapshot
import com.phonecam.pro.core.common.ThermalStatus
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/** Reports Android thermal status/headroom and power state without inventing temperature. */
class AndroidTelemetryMonitor(context: Context) : AutoCloseable {
    private val applicationContext = context.applicationContext
    private val powerManager = applicationContext.getSystemService(PowerManager::class.java)
    private val listenerExecutor: ExecutorService = Executors.newSingleThreadExecutor { runnable ->
        Thread(runnable, "phonecam-thermal-listener")
    }
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val headroomLock = Any()
    private var cachedHeadroom: Float? = null
    private var lastHeadroomReadAtMillis = Long.MIN_VALUE
    private val _snapshot = MutableStateFlow(readSnapshot())
    private var pollJob: Job? = null
    private var listenerRegistered = false

    private val thermalListener = PowerManager.OnThermalStatusChangedListener {
        _snapshot.value = readSnapshot()
    }

    val snapshot: StateFlow<ThermalSnapshot> = _snapshot.asStateFlow()

    fun start() {
        if (!listenerRegistered) {
            powerManager.addThermalStatusListener(listenerExecutor, thermalListener)
            listenerRegistered = true
        }
        if (pollJob?.isActive == true) return
        pollJob = scope.launch {
            while (isActive) {
                _snapshot.value = readSnapshot()
                delay(HEADROOM_POLL_INTERVAL_MILLIS)
            }
        }
    }

    fun stop() {
        pollJob?.cancel()
        pollJob = null
        if (listenerRegistered) {
            runCatching { powerManager.removeThermalStatusListener(thermalListener) }
            listenerRegistered = false
        }
    }

    override fun close() {
        stop()
        scope.cancel()
        listenerExecutor.shutdownNow()
    }

    private fun readSnapshot(): ThermalSnapshot {
        val batteryIntent = applicationContext.registerReceiver(
            null,
            IntentFilter(Intent.ACTION_BATTERY_CHANGED),
        )
        val level = batteryIntent?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = batteryIntent?.getIntExtra(BatteryManager.EXTRA_SCALE, -1) ?: -1
        val batteryPercent = if (level >= 0 && scale > 0) level * 100 / scale else null
        val batteryStatus = batteryIntent?.getIntExtra(BatteryManager.EXTRA_STATUS, -1)
        val charging = batteryStatus == BatteryManager.BATTERY_STATUS_CHARGING ||
            batteryStatus == BatteryManager.BATTERY_STATUS_FULL
        val headroom = readHeadroomAtAllowedRate()

        return ThermalSnapshot(
            status = powerManager.currentThermalStatus.toDomainStatus(),
            headroom = headroom,
            batteryPercent = batteryPercent,
            charging = charging,
            powerSaveMode = powerManager.isPowerSaveMode,
        )
    }

    private fun readHeadroomAtAllowedRate(): Float? = synchronized(headroomLock) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) return@synchronized null
        val now = SystemClock.elapsedRealtime()
        val elapsed = if (lastHeadroomReadAtMillis == Long.MIN_VALUE) {
            Long.MAX_VALUE
        } else {
            now - lastHeadroomReadAtMillis
        }
        if (elapsed < HEADROOM_POLL_INTERVAL_MILLIS) return@synchronized cachedHeadroom

        lastHeadroomReadAtMillis = now
        cachedHeadroom = runCatching { powerManager.getThermalHeadroom(0) }
            .getOrNull()
            ?.takeIf { it.isFinite() }
        cachedHeadroom
    }

    private fun Int.toDomainStatus(): ThermalStatus = when (this) {
        PowerManager.THERMAL_STATUS_NONE -> ThermalStatus.NONE
        PowerManager.THERMAL_STATUS_LIGHT -> ThermalStatus.LIGHT
        PowerManager.THERMAL_STATUS_MODERATE -> ThermalStatus.MODERATE
        PowerManager.THERMAL_STATUS_SEVERE -> ThermalStatus.SEVERE
        PowerManager.THERMAL_STATUS_CRITICAL -> ThermalStatus.CRITICAL
        PowerManager.THERMAL_STATUS_EMERGENCY -> ThermalStatus.EMERGENCY
        PowerManager.THERMAL_STATUS_SHUTDOWN -> ThermalStatus.SHUTDOWN
        else -> ThermalStatus.UNKNOWN
    }

    private companion object {
        const val HEADROOM_POLL_INTERVAL_MILLIS = 10_000L
    }
}
