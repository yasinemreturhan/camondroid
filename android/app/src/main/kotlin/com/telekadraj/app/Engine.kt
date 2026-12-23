package com.telekadraj.app

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.os.BatteryManager
import android.os.Build
import android.media.MediaRecorder
import android.os.PowerManager
import android.provider.Settings
import android.util.Log
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONArray
import org.json.JSONObject
import org.webrtc.AudioTrack
import org.webrtc.DataChannel
import org.webrtc.DefaultVideoDecoderFactory
import org.webrtc.DefaultVideoEncoderFactory
import org.webrtc.EglBase
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.MediaStreamTrack
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpParameters
import org.webrtc.RtpSender
import org.webrtc.RtpTransceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import org.webrtc.VideoTrack
import org.webrtc.audio.JavaAudioDeviceModule
import java.nio.ByteBuffer

enum class Link { Connecting, Searching, Live }

data class LiveState(
    val pc: String,
    val link: Link = Link.Connecting,
    val lenses: List<Lens> = emptyList(),
    val lens: Lens? = null,
    val zoom: Float = 1f,
    val zoomRange: ClosedFloatingPointRange<Float> = 1f..1f,
    val torch: Boolean? = null,
    val mic: Boolean = false,
    val mirror: Boolean = false,
    val hot: Boolean = false,
    val cameraBusy: Boolean = false,
)

/** One running camera: captures, encodes in hardware and keeps the connection to the PC alive. Main thread only. */
class Engine(private val context: Context, private var pc: Computer, private val onMic: (Boolean) -> Boolean, private val onEnd: (Int?) -> Unit) {
    val state = MutableStateFlow(LiveState(pc.name))
    val egl: EglBase = EglBase.create()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val prefs = context.getSharedPreferences("telekadraj", Context.MODE_PRIVATE)
    private val audioModule = JavaAudioDeviceModule.builder(context)
        // The default source is tuned for phone calls and sounds thin; this one is meant for filming.
        .setAudioSource(MediaRecorder.AudioSource.CAMCORDER)
        .setUseHardwareAcousticEchoCanceler(false).setUseHardwareNoiseSuppressor(false).createAudioDeviceModule()
    private val factory: PeerConnectionFactory
    private val source by lazy { factory.createVideoSource(false) }
    val video: VideoTrack
    private var audio: AudioTrack? = null
    private val camera: PhoneCamera
    private var quality = prefs.getString("quality", null) ?: "1080p30"
    private var connection: PeerConnection? = null
    private var channel: DataChannel? = null
    private var videoSender: RtpSender? = null
    private var audioSender: RtpSender? = null
    private var encodeMs = 10.0
    private var encoded = 0.0 to 0L
    private var thermal = PowerManager.THERMAL_STATUS_NONE
    private val power = context.getSystemService(PowerManager::class.java)
    private val thermalListener = PowerManager.OnThermalStatusChangedListener { s ->
        scope.launch { thermal = s; tune(); state.update { it.copy(hot = s >= PowerManager.THERMAL_STATUS_SEVERE) }; tell() }
    }

    init {
        PeerConnectionFactory.initialize(PeerConnectionFactory.InitializationOptions.builder(context.applicationContext).createInitializationOptions())
        factory = PeerConnectionFactory.builder()
            .setAudioDeviceModule(audioModule)
            .setVideoEncoderFactory(DefaultVideoEncoderFactory(egl.eglBaseContext, true, false))
            .setVideoDecoderFactory(DefaultVideoDecoderFactory(egl.eglBaseContext))
            .createPeerConnectionFactory()
        video = factory.createVideoTrack("video", source)
        camera = PhoneCamera(context, egl.eglBaseContext, source.capturerObserver) { scope.launch { cameraLost() } }
        power.addThermalStatusListener(context.mainExecutor, thermalListener)
        val lens = camera.lenses.find { it.id == prefs.getString("lens", null) } ?: camera.lenses.firstOrNull()
        state.update { it.copy(lenses = camera.lenses) }
        if (lens != null) openCamera(lens)
        scope.launch { stayConnected() }
        scope.launch { while (isActive) { delay(5000); measure(); tell() } }
    }

    // ---- connection ----

    private suspend fun stayConnected() {
        var failures = 0
        while (scope.isActive) {
            val address = Http.find(pc)
            val ended = CompletableDeferred<Unit>()
            val ok = address != null && runCatching { connect(address, ended) }.onFailure { Log.w(TAG, "connect", it) }.getOrDefault(false)
            if (ok) {
                failures = 0
                ended.await()
                state.update { it.copy(link = Link.Connecting) }
            } else if (++failures > 1) state.update { it.copy(link = Link.Searching) }
            disconnect()
            delay(if (failures == 0) 300 else 1500)
        }
    }

    private suspend fun connect(address: String, ended: CompletableDeferred<Unit>): Boolean {
        val gathered = CompletableDeferred<Unit>()
        val opened = CompletableDeferred<Boolean>()
        val lost = { opened.complete(false); ended.complete(Unit); Unit }
        val config = PeerConnection.RTCConfiguration(emptyList()).apply {
            sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN
            bundlePolicy = PeerConnection.BundlePolicy.MAXBUNDLE
            tcpCandidatePolicy = PeerConnection.TcpCandidatePolicy.DISABLED
        }
        val c = factory.createPeerConnection(config, object : PeerConnection.Observer {
            override fun onIceGatheringChange(s: PeerConnection.IceGatheringState) { if (s == PeerConnection.IceGatheringState.COMPLETE) gathered.complete(Unit) }
            override fun onConnectionChange(s: PeerConnection.PeerConnectionState) {
                if (s == PeerConnection.PeerConnectionState.FAILED) lost()
                if (s == PeerConnection.PeerConnectionState.DISCONNECTED) scope.launch {
                    delay(2500)
                    if (connection?.connectionState() == PeerConnection.PeerConnectionState.DISCONNECTED) lost()
                }
            }
            override fun onSignalingChange(s: PeerConnection.SignalingState) {}
            override fun onIceConnectionChange(s: PeerConnection.IceConnectionState) {}
            override fun onIceConnectionReceivingChange(b: Boolean) {}
            override fun onIceCandidate(c: IceCandidate) {}
            override fun onIceCandidatesRemoved(c: Array<IceCandidate>) {}
            override fun onAddStream(s: MediaStream) {}
            override fun onRemoveStream(s: MediaStream) {}
            override fun onDataChannel(d: DataChannel) {}
            override fun onRenegotiationNeeded() {}
        }) ?: return false
        connection = c
        val d = c.createDataChannel("control", DataChannel.Init())
        channel = d
        d.registerObserver(object : DataChannel.Observer {
            override fun onBufferedAmountChange(n: Long) {}
            override fun onStateChange() = when (d.state()) {
                DataChannel.State.OPEN -> { opened.complete(true); Unit }
                DataChannel.State.CLOSED -> lost()
                else -> {}
            }
            override fun onMessage(b: DataChannel.Buffer) {
                val text = ByteArray(b.data.remaining()).also(b.data::get).decodeToString()
                scope.launch { runCatching { command(JSONObject(text)) }.onFailure { Log.w(TAG, "command", it) } }
            }
        })
        val send = RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.SEND_ONLY)
        val v = c.addTransceiver(video, send)
        videoSender = v.sender
        audioSender = c.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_AUDIO, send).sender.also { it.setTrack(audio, false) }
        val codecs = factory.getRtpSenderCapabilities(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO).codecs
        v.setCodecPreferences(codecs.sortedBy { when (it.name.uppercase()) { "H264" -> 0; "VP8" -> 1; else -> 2 } })

        val offer = CompletableDeferred<SessionDescription>()
        c.createOffer(sdp(offer), MediaConstraints())
        val set = CompletableDeferred<SessionDescription>()
        c.setLocalDescription(sdp(set), offer.await())
        set.await()
        withTimeoutOrNull(1500) { gathered.await() }

        val reply = Http.post(pc, address, JSONObject().apply {
            put("id", Computer.phoneId(context)); put("name", phoneName()); put("key", pc.key); put("token", pc.token)
            put("sdp", c.localDescription.description)
        })
        reply.optString("token").ifEmpty { null }?.let { pc = pc.copy(token = it, key = null) }
        when (reply.optString("error")) {
            "" -> {}
            "unpaired" -> { Computer.forget(context); onEnd(R.string.unpaired); return false }
            "full" -> { onEnd(R.string.full); return false }
            else -> return false
        }
        pc = pc.copy(name = reply.getString("pc"), addresses = (listOf(address) + pc.addresses).distinct().take(6))
        pc.save(context)
        val answered = CompletableDeferred<SessionDescription>()
        c.setRemoteDescription(sdp(answered), SessionDescription(SessionDescription.Type.ANSWER, reply.getString("sdp")))
        answered.await()
        if (withTimeoutOrNull(8000) { opened.await() } != true) return false
        tune()
        state.update { it.copy(link = Link.Live, pc = pc.name) }
        tell()
        return true
    }

    private fun sdp(result: CompletableDeferred<SessionDescription>) = object : SdpObserver {
        override fun onCreateSuccess(d: SessionDescription) { result.complete(d) }
        override fun onSetSuccess() { result.complete(SessionDescription(SessionDescription.Type.OFFER, "")) }
        override fun onCreateFailure(e: String?) { result.completeExceptionally(IllegalStateException(e)) }
        override fun onSetFailure(e: String?) { result.completeExceptionally(IllegalStateException(e)) }
    }

    private fun disconnect() {
        val (d, c) = channel to connection
        channel = null; connection = null; videoSender = null; audioSender = null
        encoded = 0.0 to 0L
        d?.unregisterObserver()
        d?.dispose()
        c?.dispose()
    }

    /** Constant picture size for OBS, plenty of bits for a LAN, less work when the phone overheats. */
    private fun tune() {
        val s = videoSender ?: return
        val p = s.parameters
        val e = p.encodings.firstOrNull() ?: return
        val (size, fps) = PhoneCamera.parse(quality)
        val hot = thermal >= PowerManager.THERMAL_STATUS_SEVERE
        e.maxBitrateBps = ((if (size.height >= 1080) 12_000_000 else 7_000_000) * (if (fps > 30) 1.5 else 1.0) * (if (hot) .5 else 1.0)).toInt()
        e.maxFramerate = when { thermal >= PowerManager.THERMAL_STATUS_CRITICAL -> 20; hot -> 30; else -> fps }
        p.degradationPreference = RtpParameters.DegradationPreference.MAINTAIN_RESOLUTION
        s.parameters = p
    }

    private fun measure() = connection?.getStats { report ->
        val v = report.statsMap.values.find { it.type == "outbound-rtp" && it.members["kind"] == "video" } ?: return@getStats
        val time = v.members["totalEncodeTime"] as? Double ?: return@getStats
        val frames = (v.members["framesEncoded"] as? Number)?.toLong() ?: return@getStats
        scope.launch {
            if (frames > encoded.second) encodeMs = (time - encoded.first) / (frames - encoded.second) * 1000
            encoded = time to frames
        }
    }

    // ---- camera and controls ----

    private fun openCamera(lens: Lens) {
        val options = camera.qualities(lens)
        if (quality !in options) quality = options.first()
        prefs.edit().putString("lens", lens.id).putString("quality", quality).apply()
        camera.open(lens, quality)
        tune()
        scope.launch { delay(400); refresh() }
        state.update { it.copy(lens = lens, cameraBusy = false) }
    }

    private suspend fun cameraLost() {
        state.update { it.copy(cameraBusy = true) }
        delay(1500)
        state.value.lens?.let(::openCamera)
    }

    fun setLens(lens: Lens) = openCamera(lens)
    fun setZoom(v: Float) { camera.setZoom(v); state.update { it.copy(zoom = v) } }
    fun setTorch(on: Boolean) { camera.setTorch(on); state.update { it.copy(torch = on) }; tell() }
    fun askRotate() = send(JSONObject().put("t", "rotate"))
    fun askMirror() = send(JSONObject().put("t", "mirror"))

    fun setMic(on: Boolean) {
        val allowed = context.checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        val now = on && allowed && onMic(true)
        if (!now) onMic(false)
        if (now && audio == null) audio = factory.createAudioTrack("audio", factory.createAudioSource(MediaConstraints().apply {
            mandatory.add(MediaConstraints.KeyValuePair("googEchoCancellation", "false"))
            mandatory.add(MediaConstraints.KeyValuePair("googNoiseSuppression", "true"))
            mandatory.add(MediaConstraints.KeyValuePair("googAutoGainControl", "true"))
        }))
        audioSender?.setTrack(if (now) audio else null, false)
        state.update { it.copy(mic = now) }
        tell()
    }

    private fun command(m: JSONObject) {
        when (m.getString("t")) {
            "view" -> state.update { it.copy(mirror = m.getBoolean("mirror")) }
            "forget" -> { Computer.forget(context); onEnd(R.string.unpaired) }
            "set" -> when (m.getString("k")) {
                "lens" -> camera.lenses.find { it.id == m.getString("v") }?.let(::openCamera)
                "quality" -> state.value.lens?.let { if (m.getString("v") in camera.qualities(it)) { quality = m.getString("v"); openCamera(it) } }
                "zoom" -> setZoom(m.getDouble("v").toFloat())
                "light" -> camera.setLight(m.getDouble("v").toFloat())
                "torch" -> setTorch(m.getBoolean("v"))
                "mic" -> setMic(m.getBoolean("v"))
            }
        }
    }

    private fun refresh() {
        state.update { it.copy(zoom = camera.zoom, zoomRange = camera.zoomRange, torch = if (camera.hasTorch) camera.torch else null) }
        tell()
    }

    private fun tell() {
        val lens = state.value.lens ?: return
        val battery = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        fun range(r: ClosedFloatingPointRange<Float>, v: Float) = if (r.endInclusive > r.start) JSONArray(listOf(r.start.toDouble(), r.endInclusive.toDouble(), v.toDouble())) else JSONObject.NULL
        send(JSONObject().apply {
            put("t", "state")
            put("lenses", JSONArray(camera.lenses.map { JSONObject().put("id", it.id).put("label", it.label) }))
            put("lens", lens.id)
            put("zoom", range(camera.zoomRange, state.value.zoom))
            put("light", range(camera.lightRange, camera.light))
            put("torch", state.value.torch ?: JSONObject.NULL)
            put("mic", state.value.mic)
            put("quality", quality)
            put("qualities", JSONArray(camera.qualities(lens)))
            battery?.let {
                put("battery", it.getIntExtra(BatteryManager.EXTRA_LEVEL, 0) * 100 / it.getIntExtra(BatteryManager.EXTRA_SCALE, 100).coerceAtLeast(1))
                put("charging", it.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0)
            }
            put("hot", state.value.hot)
            put("enc", encodeMs)
        })
    }

    private fun send(m: JSONObject) {
        channel?.takeIf { it.state() == DataChannel.State.OPEN }?.send(DataChannel.Buffer(ByteBuffer.wrap(m.toString().toByteArray()), false))
    }

    private fun phoneName() = Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL

    fun release() {
        send(JSONObject().put("t", "bye"))
        scope.cancel()
        power.removeThermalStatusListener(thermalListener)
        camera.release()
        disconnect()
        audio?.dispose()
        video.dispose()
        source.dispose()
        factory.dispose()
        audioModule.release()
        egl.release()
    }

    private companion object { const val TAG = "Telekadraj" }
}
