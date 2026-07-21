package com.phonecam.pro.core.network.transport

import org.junit.Assert.assertEquals
import org.junit.Test

class SessionMetricsTest {
    @Test
    fun `records and snapshots counters independent of wire format`() {
        val metrics = SessionMetrics()

        metrics.recordEncodedFrame()
        metrics.recordEncodedFrame()
        metrics.recordDroppedFrame()
        metrics.recordReconnectAttempt(3)

        val snapshot = metrics.snapshot()
        assertEquals(2L, snapshot.encodedFrames)
        assertEquals(1L, snapshot.droppedFrames)
        assertEquals(3, snapshot.reconnectAttempt)
    }

    @Test
    fun `reset clears frame counters but keeps reconnect attempt`() {
        val metrics = SessionMetrics()
        metrics.recordEncodedFrame()
        metrics.recordDroppedFrame()
        metrics.recordReconnectAttempt(2)

        metrics.reset()

        val snapshot = metrics.snapshot()
        assertEquals(0L, snapshot.encodedFrames)
        assertEquals(0L, snapshot.droppedFrames)
        assertEquals(2, snapshot.reconnectAttempt)
    }
}
