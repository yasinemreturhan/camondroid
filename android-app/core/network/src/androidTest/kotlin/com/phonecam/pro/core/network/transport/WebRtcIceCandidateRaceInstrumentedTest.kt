package com.phonecam.pro.core.network.transport

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.WireIceCandidate
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Test
import org.junit.runner.RunWith
import org.webrtc.Camera2Enumerator

/**
 * Reproduces the crash a real device hit: the desktop starts gathering (and sending) ICE
 * candidates as soon as it creates the SDP answer, which can reach the phone before the answer
 * frame itself does. Calling PeerConnection.addIceCandidate() before setRemoteDescription()
 * aborts the native WebRTC library (RTC_CHECK failure -- not a catchable Kotlin exception), so
 * WebRtcMediaTransport now queues candidates that arrive before the answer instead of applying
 * them immediately. This exercises that queuing path directly against the real native library
 * (a second in-process PeerConnectionFactory to generate "real" early candidates turned out to
 * be too fragile in this harness -- two native WebRTC stacks in one process abort with an
 * unrelated "front() called on an empty vector" native assertion).
 */
@RunWith(AndroidJUnit4::class)
class WebRtcIceCandidateRaceInstrumentedTest {
    private class RecordingSignalingTransport : SignalingTransport {
        val sent = mutableListOf<ProtocolFrame>()
        override suspend fun send(frame: ProtocolFrame) {
            sent.add(frame)
        }
        override suspend fun receive(): ProtocolFrame = throw UnsupportedOperationException("not used in this test")
        override fun close() = Unit
    }

    @Test
    fun iceCandidateArrivingBeforeStartDoesNotCrash() = runBlocking {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val signaling = RecordingSignalingTransport()
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        val transport = WebRtcMediaTransport(context, signaling, scope)
        try {
            withTimeout(10_000) {
                // No start() yet: peerConnection is null. The old code called
                // peerConnection?.addIceCandidate(...) unconditionally -- a null-safe call, so
                // this specific case never crashed, but it establishes the queue is exercised
                // before any PeerConnection exists at all.
                transport.onRemoteIceCandidate(
                    WireIceCandidate(sdpMid = "0", sdpMLineIndex = 0, candidate = "candidate:1 1 UDP 1 10.0.0.2 5600 typ host"),
                )
            }
        } finally {
            transport.stop()
            scope.cancel()
        }
    }

    @Test
    fun iceCandidateArrivingAfterStartButBeforeAnswerIsQueuedNotAppliedImmediately() = runBlocking {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val cameraId = Camera2Enumerator(context).deviceNames.first()
        val signaling = RecordingSignalingTransport()
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        val transport = WebRtcMediaTransport(context, signaling, scope)
        try {
            withTimeout(30_000) {
                transport.start(cameraId, 1280, 720, 30)
                transport.createAndSendOffer()

                // The real PeerConnection now exists but no remote description has been set.
                // Before the fix this called native addIceCandidate() here and aborted the
                // process; now it must just queue silently.
                transport.onRemoteIceCandidate(
                    WireIceCandidate(sdpMid = "0", sdpMLineIndex = 0, candidate = "candidate:1 1 UDP 1 10.0.0.2 5600 typ host"),
                )
            }
        } finally {
            transport.stop()
            scope.cancel()
        }
        assert(signaling.sent.isNotEmpty()) { "Expected an SDP offer to have been sent" }
    }
}
