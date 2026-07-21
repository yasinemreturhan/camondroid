package com.phonecam.pro.core.network.transport

import com.phonecam.pro.core.network.ProtocolFrame
import java.io.Closeable

/**
 * Pairing/auth/config/control/telemetry channel. Stays on pinned TLS regardless of
 * which [MediaTransport] carries video/audio (see docs/transport-evolution.md).
 */
interface SignalingTransport : Closeable {
    suspend fun send(frame: ProtocolFrame)

    suspend fun receive(): ProtocolFrame
}
