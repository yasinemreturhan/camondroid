package com.phonecam.pro.core.network.transport

import android.content.Context
import com.phonecam.pro.core.network.WireIceCandidate
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import org.webrtc.Camera2Enumerator
import org.webrtc.CameraVideoCapturer
import org.webrtc.DataChannel
import org.webrtc.DefaultVideoDecoderFactory
import org.webrtc.DefaultVideoEncoderFactory
import org.webrtc.EglBase
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpReceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import org.webrtc.SurfaceTextureHelper
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Media transport backed by a real WebRTC [PeerConnection] (Google's native WebRTC via the
 * webrtc-sdk prebuilt AAR), sending video only for this spike: audio needs an Opus encoder
 * added to the capture pipeline first (see docs/transport-evolution.md, phase T2). The phone
 * always creates the SDP offer since it already initiates the PCP1/TLS session; SDP/ICE ride
 * the existing [SignalingTransport] via [WebRtcSignalingCodec].
 *
 * WebRTC owns capture and encoding here (Camera2Capturer + its own hardware encoder), not the
 * existing [com.phonecam.pro.core.media.H264SurfaceEncoder] pipeline used by [Pcp1Transport].
 *
 * All calls into the WebRTC SDK run on [Dispatchers.Main]: PeerConnectionFactory,
 * Camera2Enumerator and SurfaceTextureHelper create Handlers bound to the calling thread and
 * crash with "Looper.prepare() wasn't called" if invoked from [Dispatchers.Default], which is
 * what this class was originally (incorrectly) driven from.
 */
class WebRtcMediaTransport(
    private val context: Context,
    private val signaling: SignalingTransport,
    private val scope: CoroutineScope,
) {
    private var eglBase: EglBase? = null
    private var factory: PeerConnectionFactory? = null
    private var peerConnection: PeerConnection? = null
    private var capturer: CameraVideoCapturer? = null
    private var surfaceTextureHelper: SurfaceTextureHelper? = null
    private var remoteDescriptionSet = false
    private val pendingRemoteIceCandidates = mutableListOf<WireIceCandidate>()

    suspend fun start(cameraId: String, width: Int, height: Int, fps: Int): Unit = withContext(Dispatchers.Main) {
        check(peerConnection == null) { "WebRtcMediaTransport already started" }
        ensureFactoryInitialized()

        val base = EglBase.create()
        eglBase = base
        val encoderFactory = DefaultVideoEncoderFactory(base.eglBaseContext, true, true)
        val decoderFactory = DefaultVideoDecoderFactory(base.eglBaseContext)
        val createdFactory = PeerConnectionFactory.builder()
            .setVideoEncoderFactory(encoderFactory)
            .setVideoDecoderFactory(decoderFactory)
            .createPeerConnectionFactory()
        factory = createdFactory

        val enumerator = Camera2Enumerator(context)
        val createdCapturer = enumerator.createCapturer(cameraId, NoopCameraEventsHandler)
            ?: error("Camera2Enumerator could not create a capturer for camera $cameraId")
        capturer = createdCapturer
        val helper = SurfaceTextureHelper.create("WebRtcCaptureThread", base.eglBaseContext)
        surfaceTextureHelper = helper
        val videoSource = createdFactory.createVideoSource(false)
        createdCapturer.initialize(helper, context.applicationContext, videoSource.capturerObserver)
        createdCapturer.startCapture(width, height, fps)
        val videoTrack = createdFactory.createVideoTrack("phonecam-video", videoSource)

        val rtcConfig = PeerConnection.RTCConfiguration(emptyList())
        val connection = createdFactory.createPeerConnection(rtcConfig, PeerConnectionObserver())
            ?: error("Failed to create PeerConnection")
        peerConnection = connection
        connection.addTrack(videoTrack)
    }

    /** Creates a local SDP offer, sets it as the local description, and sends it over [signaling]. */
    suspend fun createAndSendOffer(): Unit = withContext(Dispatchers.Main) {
        val connection = peerConnection ?: error("start() has not been called")
        val offer = createSdp { observer -> connection.createOffer(observer, MediaConstraints()) }
        setLocalDescription(connection, offer)
        signaling.send(WebRtcSignalingCodec.offerFrame(offer.description))
    }

    /**
     * Applies an SDP answer received from the desktop over [signaling]. The desktop starts
     * gathering (and sending) its ICE candidates as soon as it creates the answer, which races
     * ahead of the answer frame itself over the network -- candidates can and do arrive here
     * before this runs. Calling [PeerConnection.addIceCandidate] before a remote description is
     * set crashes the native WebRTC library (RTC_CHECK failure, not a catchable exception), so
     * [onRemoteIceCandidate] queues candidates until this has completed.
     */
    suspend fun onRemoteAnswer(sdp: String): Unit = withContext(Dispatchers.Main) {
        val connection = peerConnection ?: error("start() has not been called")
        setRemoteDescription(connection, SessionDescription(SessionDescription.Type.ANSWER, sdp))
        remoteDescriptionSet = true
        val queued = pendingRemoteIceCandidates.toList()
        pendingRemoteIceCandidates.clear()
        queued.forEach { connection.addIceCandidate(IceCandidate(it.sdpMid, it.sdpMLineIndex, it.candidate)) }
    }

    suspend fun onRemoteIceCandidate(candidate: WireIceCandidate): Unit = withContext(Dispatchers.Main) {
        val connection = peerConnection
        if (connection == null || !remoteDescriptionSet) {
            pendingRemoteIceCandidates.add(candidate)
            return@withContext
        }
        connection.addIceCandidate(IceCandidate(candidate.sdpMid, candidate.sdpMLineIndex, candidate.candidate))
    }

    /** Synchronous teardown so it can be called from non-suspend lifecycle callbacks (onDestroy etc.). */
    fun stop() {
        if (peerConnection == null && capturer == null) return
        runBlocking(Dispatchers.Main.immediate) {
            runCatching { capturer?.stopCapture() }
            peerConnection?.close()
            peerConnection?.dispose()
            capturer?.dispose()
            surfaceTextureHelper?.dispose()
            factory?.dispose()
            eglBase?.release()
            peerConnection = null
            capturer = null
            surfaceTextureHelper = null
            factory = null
            eglBase = null
            remoteDescriptionSet = false
            pendingRemoteIceCandidates.clear()
        }
    }

    private fun ensureFactoryInitialized() {
        if (factoryInitialized) return
        synchronized(Companion) {
            if (factoryInitialized) return
            PeerConnectionFactory.initialize(
                PeerConnectionFactory.InitializationOptions.builder(context.applicationContext)
                    .createInitializationOptions(),
            )
            factoryInitialized = true
        }
    }

    private inner class PeerConnectionObserver : PeerConnection.Observer {
        override fun onSignalingChange(newState: PeerConnection.SignalingState?) = Unit
        override fun onIceConnectionChange(newState: PeerConnection.IceConnectionState?) = Unit
        override fun onIceConnectionReceivingChange(receiving: Boolean) = Unit
        override fun onIceGatheringChange(newState: PeerConnection.IceGatheringState?) = Unit
        override fun onIceCandidate(candidate: IceCandidate) {
            scope.launch(Dispatchers.IO) {
                signaling.send(
                    WebRtcSignalingCodec.iceCandidateFrame(
                        WireIceCandidate(
                            sdpMid = candidate.sdpMid,
                            sdpMLineIndex = candidate.sdpMLineIndex,
                            candidate = candidate.sdp,
                        ),
                    ),
                )
            }
        }
        override fun onIceCandidatesRemoved(candidates: Array<out IceCandidate>?) = Unit
        override fun onAddStream(stream: MediaStream?) = Unit
        override fun onRemoveStream(stream: MediaStream?) = Unit
        override fun onDataChannel(channel: DataChannel?) = Unit
        override fun onRenegotiationNeeded() = Unit
        override fun onAddTrack(receiver: RtpReceiver?, streams: Array<out MediaStream>?) = Unit
    }

    private object NoopCameraEventsHandler : CameraVideoCapturer.CameraEventsHandler {
        override fun onCameraError(errorDescription: String) = Unit
        override fun onCameraDisconnected() = Unit
        override fun onCameraFreezed(errorDescription: String) = Unit
        override fun onCameraOpening(cameraName: String) = Unit
        override fun onFirstFrameAvailable() = Unit
        override fun onCameraClosed() = Unit
    }

    private companion object {
        @Volatile private var factoryInitialized = false

        suspend fun createSdp(create: (SdpObserver) -> Unit): SessionDescription =
            suspendCancellableCoroutine { continuation ->
                create(
                    object : SdpObserver {
                        override fun onCreateSuccess(description: SessionDescription) = continuation.resume(description)
                        override fun onCreateFailure(error: String?) =
                            continuation.resumeWithException(IllegalStateException("SDP creation failed: $error"))
                        override fun onSetSuccess() = Unit
                        override fun onSetFailure(error: String?) = Unit
                    },
                )
            }

        suspend fun setLocalDescription(connection: PeerConnection, description: SessionDescription) =
            suspendCancellableCoroutine { continuation ->
                connection.setLocalDescription(
                    object : SdpObserver {
                        override fun onCreateSuccess(description: SessionDescription?) = Unit
                        override fun onCreateFailure(error: String?) = Unit
                        override fun onSetSuccess() = continuation.resume(Unit)
                        override fun onSetFailure(error: String?) =
                            continuation.resumeWithException(IllegalStateException("setLocalDescription failed: $error"))
                    },
                    description,
                )
            }

        suspend fun setRemoteDescription(connection: PeerConnection, description: SessionDescription) =
            suspendCancellableCoroutine { continuation ->
                connection.setRemoteDescription(
                    object : SdpObserver {
                        override fun onCreateSuccess(description: SessionDescription?) = Unit
                        override fun onCreateFailure(error: String?) = Unit
                        override fun onSetSuccess() = continuation.resume(Unit)
                        override fun onSetFailure(error: String?) =
                            continuation.resumeWithException(IllegalStateException("setRemoteDescription failed: $error"))
                    },
                    description,
                )
            }
    }
}
