package com.telekadraj.app

import android.annotation.SuppressLint
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import kotlinx.coroutines.flow.MutableStateFlow

/** Keeps the camera running with the screen off. */
class CameraService : Service() {
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null

    override fun onBind(intent: Intent?) = null

    @SuppressLint("WakelockTimeout")
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val pc = Computer.load(this)
        if (intent?.action == STOP || pc == null) { stopSelf(); return START_NOT_STICKY }
        try { foreground(false) } catch (_: Exception) { stopSelf(); return START_NOT_STICKY }
        if (engine.value == null) {
            wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "Telekadraj:camera").apply { acquire() }
            @Suppress("DEPRECATION")
            val mode = WifiManager.WIFI_MODE_FULL_LOW_LATENCY
            wifi = applicationContext.getSystemService(WifiManager::class.java).createWifiLock(mode, "Telekadraj").apply { acquire() }
            message.value = null
            engine.value = Engine(this, pc, ::foreground) { reason -> message.value = reason; stopSelf() }
        }
        return START_NOT_STICKY
    }

    private fun foreground(mic: Boolean): Boolean = try {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel("camera", getString(R.string.channel), NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, CameraService::class.java).setAction(STOP), PendingIntent.FLAG_IMMUTABLE)
        val notification: Notification = NotificationCompat.Builder(this, "camera")
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(getString(R.string.channel))
            .setContentText(Computer.load(this)?.name)
            .setContentIntent(open).setOngoing(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .addAction(0, getString(R.string.stop), stop).build()
        if (Build.VERSION.SDK_INT >= 30) startForeground(1, notification,
            ServiceInfo.FOREGROUND_SERVICE_TYPE_CAMERA or if (mic) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0)
        else startForeground(1, notification)
        true
    } catch (e: SecurityException) {
        if (!mic) throw e
        false // Android refuses to add the microphone while the app is in the background
    }

    override fun onDestroy() {
        engine.value?.let { engine.value = null; it.release() }
        wake?.release()
        wifi?.release()
    }

    companion object {
        private const val STOP = "stop"
        val engine = MutableStateFlow<Engine?>(null)
        val message = MutableStateFlow<Int?>(null)
        fun start(c: Context) = c.startForegroundService(Intent(c, CameraService::class.java))
        fun stop(c: Context) { c.stopService(Intent(c, CameraService::class.java)) }
    }
}
