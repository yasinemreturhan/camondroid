package com.phonecam.pro.core.network.transport

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.phonecam.pro.core.network.ProtocolFrame
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.webrtc.Camera2Enumerator

/**
 * Runs on a real Android runtime (emulator/device) since PeerConnectionFactory loads a native
 * .so that a plain JVM unit test cannot. Exercises the exact crash reported after enabling the
 * experimental WebRTC transport: start() + createAndSendOffer() must not throw.
 */
@RunWith(AndroidJUnit4::class)
class WebRtcMediaTransportInstrumentedTest {
    private class FakeSignalingTransport : SignalingTransport {
        val sent = mutableListOf<ProtocolFrame>()
        override suspend fun send(frame: ProtocolFrame) {
            sent.add(frame)
        }
        override suspend fun receive(): ProtocolFrame = throw UnsupportedOperationException("not used in this test")
        override fun close() = Unit
    }

    @Test
    fun startAndCreateOfferDoNotCrashOnARealAndroidRuntime() = runBlocking {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val cameraId = Camera2Enumerator(context).deviceNames.first()
        val signaling = FakeSignalingTransport()
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        val transport = WebRtcMediaTransport(context, signaling, scope)
        try {
            withTimeout(30_000) {
                transport.start(cameraId, 1280, 720, 30)
                transport.createAndSendOffer()
            }
        } finally {
            transport.stop()
            scope.cancel()
        }
        assertTrue("Expected an SDP offer to have been sent", signaling.sent.isNotEmpty())
    }
}
