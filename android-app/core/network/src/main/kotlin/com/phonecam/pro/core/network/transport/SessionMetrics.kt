package com.phonecam.pro.core.network.transport

import java.util.concurrent.atomic.AtomicLong

/**
 * Per-session counters kept independent of the wire format so they can back both
 * today's PCP1 [com.phonecam.pro.core.network.WireTelemetry] frames and a future
 * WebRTC `getStats()` bridge without changing call sites.
 */
class SessionMetrics {
    private val encodedFrames = AtomicLong()
    private val droppedFrames = AtomicLong()
    private val reconnectAttempt = AtomicLong()

    fun recordEncodedFrame(): Long = encodedFrames.incrementAndGet()

    fun recordDroppedFrame(): Long = droppedFrames.incrementAndGet()

    fun recordReconnectAttempt(attempt: Int) {
        reconnectAttempt.set(attempt.toLong())
    }

    fun reset() {
        encodedFrames.set(0)
        droppedFrames.set(0)
    }

    fun snapshot(): SessionMetricsSnapshot = SessionMetricsSnapshot(
        encodedFrames = encodedFrames.get(),
        droppedFrames = droppedFrames.get(),
        reconnectAttempt = reconnectAttempt.get().toInt(),
    )
}

data class SessionMetricsSnapshot(
    val encodedFrames: Long,
    val droppedFrames: Long,
    val reconnectAttempt: Int,
)
