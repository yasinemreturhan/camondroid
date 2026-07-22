package com.phonecam.pro.service.streaming

import android.Manifest
import android.annotation.SuppressLint
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.hardware.camera2.CameraManager
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.phonecam.pro.core.common.ThermalPolicy
import com.phonecam.pro.core.common.ThermalSnapshot
import com.phonecam.pro.core.common.VideoProfile
import com.phonecam.pro.core.common.VideoSize
import com.phonecam.pro.core.media.EncodedVideoFrame
import com.phonecam.pro.core.media.H264SurfaceEncoder
import com.phonecam.pro.core.media.PcmAudioCapture
import com.phonecam.pro.core.media.PcmAudioFrame
import com.phonecam.pro.core.media.StreamingCameraController
import com.phonecam.pro.core.network.AuthAck
import com.phonecam.pro.core.network.AuthRequest
import com.phonecam.pro.core.network.PinnedTlsClient
import com.phonecam.pro.core.network.PhoneCamProtocolJson
import com.phonecam.pro.core.network.ProtocolFrame
import com.phonecam.pro.core.network.ProtocolFrameType
import com.phonecam.pro.core.network.WireControl
import com.phonecam.pro.core.network.WireAudioConfig
import com.phonecam.pro.core.network.WireError
import com.phonecam.pro.core.network.WireTelemetry
import com.phonecam.pro.core.network.WireVideoConfig
import com.phonecam.pro.core.network.transport.AudioFramePacket
import com.phonecam.pro.core.network.transport.MediaTransport
import com.phonecam.pro.core.network.transport.Pcp1Transport
import com.phonecam.pro.core.network.transport.SessionMetrics
import com.phonecam.pro.core.network.transport.SignalingTransport
import com.phonecam.pro.core.network.transport.VideoFramePacket
import com.phonecam.pro.core.network.transport.WebRtcMediaTransport
import com.phonecam.pro.core.network.transport.WebRtcSignalingCodec
import com.phonecam.pro.core.security.PairedComputer
import com.phonecam.pro.core.security.PairedComputerStore
import com.phonecam.pro.core.telemetry.AndroidTelemetryMonitor
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.launch
import kotlinx.serialization.encodeToString
import java.util.concurrent.atomic.AtomicLong

/** User-started camera foreground service that streams H.264 over pinned TLS. */
class CameraStreamingService : Service() {
    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val json = PhoneCamProtocolJson
    private lateinit var pairingStore: PairedComputerStore
    private lateinit var telemetryMonitor: AndroidTelemetryMonitor
    private lateinit var cameraController: StreamingCameraController
    private lateinit var encoder: H264SurfaceEncoder
    private val audioCapture = PcmAudioCapture()
    private var sessionJob: Job? = null
    private var criticalStopJob: Job? = null
    private var userStopped = false
    private var safetyStopped = false
    private var activeTransport: Pcp1Transport? = null
    private var webRtcTransport: WebRtcMediaTransport? = null
    private var useWebRtc = false
    private var requestedCameraId = ""
    private var allowedCameraIds: List<String> = emptyList()
    private var requestedProfile = VideoProfile(VideoSize(1280, 720), 30)
    private var fallbackProfile: VideoProfile? = null
    private var requestedBitrateKbps = 3_000
    private var microphoneForegroundTypeActive = false
    private val microphoneEnabled = MutableStateFlow(false)
    private var wakeLock: PowerManager.WakeLock? = null
    private val metrics = SessionMetrics()
    private val lastQueueRecoveryNanos = AtomicLong()

    override fun onCreate() {
        super.onCreate()
        pairingStore = PairedComputerStore(this)
        telemetryMonitor = AndroidTelemetryMonitor(this)
        cameraController = StreamingCameraController(this)
        encoder = H264SurfaceEncoder()
        createNotificationChannel()
        telemetryMonitor.start()
        serviceScope.launch {
            telemetryMonitor.snapshot.collectLatest(::applyThermalPolicy)
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> stopByUser()
            ACTION_SWITCH_CAMERA -> switchToNextCamera()
            ACTION_TOGGLE_MICROPHONE -> toggleMicrophoneFromNotification()
            ACTION_START -> startFromVisibleUserAction(intent)
        }
        return START_NOT_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        sessionJob?.cancel()
        criticalStopJob?.cancel()
        activeTransport?.close()
        webRtcTransport?.stop()
        telemetryMonitor.close()
        cameraController.close()
        encoder.close()
        releaseWakeLock()
        serviceScope.cancel()
        if (!safetyStopped) StreamingServiceStateStore.update(StreamingServiceState.Idle)
        super.onDestroy()
    }

    private fun startFromVisibleUserAction(intent: Intent) {
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            StreamingServiceStateStore.update(
                StreamingServiceState.Error("Kamera izni gerekli.", "CAMERA_PERMISSION_REVOKED"),
            )
            stopSelf()
            return
        }
        val pairing = pairingStore.load()
        if (pairing == null) {
            StreamingServiceStateStore.update(
                StreamingServiceState.Error("Önce bir bilgisayar eşleştirin.", "PAIRING_REQUIRED"),
            )
            stopSelf()
            return
        }
        requestedCameraId = intent.getStringExtra(EXTRA_CAMERA_ID).orEmpty()
        allowedCameraIds = intent.getStringArrayListExtra(EXTRA_ALLOWED_CAMERA_IDS)
            ?.distinct()
            .orEmpty()
        val width = intent.getIntExtra(EXTRA_WIDTH, 0)
        val height = intent.getIntExtra(EXTRA_HEIGHT, 0)
        val fps = intent.getIntExtra(EXTRA_FPS, 0)
        if (requestedCameraId.isBlank() || requestedCameraId !in allowedCameraIds ||
            width <= 0 || height <= 0 || fps <= 0
        ) {
            StreamingServiceStateStore.update(
                StreamingServiceState.Error("Yayın profili geçersiz.", "INVALID_STREAM_PROFILE"),
            )
            stopSelf()
            return
        }
        requestedProfile = VideoProfile(VideoSize(width, height), fps)
        requestedBitrateKbps = intent.getIntExtra(EXTRA_BITRATE_KBPS, 3_000).coerceIn(500, 20_000)
        useWebRtc = intent.getBooleanExtra(EXTRA_USE_WEBRTC, false)
        val microphoneRequested = intent.getBooleanExtra(EXTRA_MICROPHONE_ENABLED, false)
        microphoneForegroundTypeActive = microphoneRequested &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        microphoneEnabled.value = microphoneForegroundTypeActive
        val fallbackWidth = intent.getIntExtra(EXTRA_FALLBACK_WIDTH, 0)
        val fallbackHeight = intent.getIntExtra(EXTRA_FALLBACK_HEIGHT, 0)
        val fallbackFps = intent.getIntExtra(EXTRA_FALLBACK_FPS, 0)
        fallbackProfile = if (fallbackWidth > 0 && fallbackHeight > 0 && fallbackFps > 0) {
            VideoProfile(VideoSize(fallbackWidth, fallbackHeight), fallbackFps)
        } else {
            null
        }
        userStopped = false
        safetyStopped = false
        val foregroundTypes = ServiceInfo.FOREGROUND_SERVICE_TYPE_CAMERA or
            (if (microphoneForegroundTypeActive) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0)
        startForeground(NOTIFICATION_ID, buildNotification(pairing, "Bağlanıyor"), foregroundTypes)
        acquireWakeLock()
        sessionJob?.cancel()
        sessionJob = serviceScope.launch { runReconnectLoop(pairing) }
    }

    private suspend fun runReconnectLoop(pairing: PairedComputer) {
        var attempt = 0
        while (serviceScope.isActive && !userStopped && !safetyStopped) {
            val delaySeconds = RECONNECT_DELAYS_SECONDS[attempt.coerceAtMost(RECONNECT_DELAYS_SECONDS.lastIndex)]
            metrics.recordReconnectAttempt(attempt)
            StreamingServiceStateStore.update(StreamingServiceState.Connecting(pairing.computerName, attempt + 1))
            updateNotification(pairing, "Bağlanıyor · deneme ${attempt + 1}")
            try {
                connectAndStream(pairing)
                attempt = 0
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (_: SecurityException) {
                userStopped = true
                StreamingServiceStateStore.update(
                    StreamingServiceState.Error("Kamera izni kaldırıldı.", "CAMERA_PERMISSION_REVOKED"),
                )
                releaseWakeLock()
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
                break
            } catch (throwable: Throwable) {
                currentCoroutineContext().ensureActive()
                if (userStopped || safetyStopped) break
                StreamingServiceStateStore.update(StreamingServiceState.Reconnecting(pairing.computerName, delaySeconds))
                updateNotification(pairing, "Bağlantı kesildi · ${delaySeconds} sn")
                delay(delaySeconds * 1_000L)
                attempt = (attempt + 1).coerceAtMost(RECONNECT_DELAYS_SECONDS.lastIndex)
            }
        }
    }

    private suspend fun connectAndStream(pairing: PairedComputer) {
        val connection = PinnedTlsClient().connect(
            pairing.host,
            pairing.port,
            pairing.certificateSha256,
        )
        val transport = Pcp1Transport(connection)
        activeTransport = transport
        try {
            transport.send(
                ProtocolFrame(
                    type = ProtocolFrameType.AUTH_REQUEST,
                    payload = json.encodeToString(
                        AuthRequest(
                            phoneId = pairingStore.phoneId(),
                            deviceToken = pairing.deviceToken,
                            phoneName = android.os.Build.MODEL,
                        ),
                    ).encodeToByteArray(),
                ),
            )
            val ackFrame = transport.receive()
            if (ackFrame.type != ProtocolFrameType.AUTH_ACK) error("Authentication response missing")
            val ack = json.decodeFromString<AuthAck>(ackFrame.payload.decodeToString())
            if (!ack.accepted) error("Desktop rejected authentication: ${ack.reason}")

            transport.send(
                ProtocolFrame(
                    type = ProtocolFrameType.VIDEO_CONFIG,
                    payload = json.encodeToString(
                        WireVideoConfig(
                            width = requestedProfile.size.width,
                            height = requestedProfile.size.height,
                            fps = requestedProfile.fps,
                            bitrateKbps = requestedBitrateKbps,
                        ),
                    ).encodeToByteArray(),
                ),
            )
            if (microphoneForegroundTypeActive) {
                transport.send(
                    ProtocolFrame(
                        type = ProtocolFrameType.AUDIO_CONFIG,
                        payload = json.encodeToString(
                            WireAudioConfig(
                                sampleRate = PcmAudioCapture.SAMPLE_RATE_HZ,
                                channels = PcmAudioCapture.CHANNEL_COUNT,
                                bitsPerSample = PcmAudioCapture.BITS_PER_SAMPLE,
                            ),
                        ).encodeToByteArray(),
                    ),
                )
            }
            streamAuthenticatedSession(transport, transport, pairing)
        } finally {
            activeTransport = null
            transport.close()
        }
    }

    @SuppressLint("MissingPermission")
    private suspend fun streamAuthenticatedSession(
        signaling: SignalingTransport,
        media: MediaTransport,
        pairing: PairedComputer,
    ) = coroutineScope {
        metrics.reset()
        val encoderErrors = Channel<Throwable>(capacity = 1)
        val audioQueue = Channel<PcmAudioFrame>(
            capacity = AUDIO_QUEUE_CAPACITY,
            onBufferOverflow = BufferOverflow.DROP_OLDEST,
        )

        var frameQueue: Channel<EncodedVideoFrame>? = null
        var writer: Job? = null
        if (useWebRtc) {
            val transport = WebRtcMediaTransport(applicationContext, signaling, this)
            webRtcTransport = transport
            try {
                transport.start(requestedCameraId, requestedProfile.size.width, requestedProfile.size.height, requestedProfile.fps)
                transport.createAndSendOffer()
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (throwable: Throwable) {
                StreamingServiceStateStore.update(
                    StreamingServiceState.Error(
                        "WebRTC (deneysel) başlatılamadı (${throwable::class.java.simpleName}): ${throwable.message}. " +
                            "Transport'u PCP1/TCP'ye çevirip tekrar dene.",
                        "WEBRTC_START_FAILED",
                    ),
                )
                throw throwable
            }
        } else {
            val queue = Channel<EncodedVideoFrame>(
                capacity = VIDEO_QUEUE_CAPACITY,
                onBufferOverflow = BufferOverflow.DROP_OLDEST,
                onUndeliveredElement = {
                    metrics.recordDroppedFrame()
                    requestQueueRecoveryKeyFrame()
                },
            )
            frameQueue = queue
            val inputSurface = encoder.start(
                profile = requestedProfile,
                bitrateKbps = requestedBitrateKbps,
                onFrame = { queue.trySend(it) },
                onError = { encoderErrors.trySend(it) },
            )
            cameraController.start(requestedCameraId, inputSurface, requestedProfile)
            encoder.requestKeyFrame()
            writer = launch {
                for (frame in queue) {
                    media.sendVideoFrame(
                        VideoFramePacket(
                            payload = frame.annexB,
                            captureTimestampNanos = frame.captureTimestampNanos,
                            presentationTimeUs = frame.presentationTimeUs,
                            keyFrame = frame.keyFrame,
                            codecConfig = frame.codecConfig,
                        ),
                    )
                    val count = metrics.recordEncodedFrame()
                    if (count % requestedProfile.fps == 0L) publishStreamingState(pairing)
                }
            }
        }
        updateNotification(pairing, "Yayın aktif")

        val reader = launch {
            while (isActive) handleInboundFrame(signaling, signaling.receive())
        }
        val telemetry = launch {
            while (isActive) {
                sendTelemetry(signaling)
                delay(TELEMETRY_INTERVAL_MILLIS)
            }
        }
        val audioWriter = launch {
            for (frame in audioQueue) {
                media.sendAudioFrame(
                    AudioFramePacket(
                        payload = frame.pcm16LittleEndian,
                        captureTimestampNanos = frame.timestampUs * 1_000,
                    ),
                )
            }
        }
        val audioCaptureJob = launch(Dispatchers.IO) {
            microphoneEnabled.collectLatest { enabled ->
                if (!enabled || !microphoneForegroundTypeActive) return@collectLatest
                try {
                    audioCapture.capture { audioQueue.trySend(it) }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (throwable: Throwable) {
                    microphoneEnabled.value = false
                    signaling.send(
                        ProtocolFrame(
                            type = ProtocolFrameType.ERROR,
                            payload = json.encodeToString(
                                WireError(
                                    code = "MICROPHONE_CAPTURE_FAILED",
                                    message = "Telefon mikrofonu başlatılamadı (${throwable::class.java.simpleName}). Video devam ediyor.",
                                    retryable = true,
                                ),
                            ).encodeToByteArray(),
                        ),
                    )
                }
            }
        }
        val encoderFailure = launch { throw encoderErrors.receive() }
        val primaryJobs = listOfNotNull(writer, reader, telemetry, encoderFailure)
        primaryJobs.forEach { job ->
            job.invokeOnCompletion { primaryJobs.forEach { other -> if (other !== job) other.cancel() } }
        }
        try {
            joinAll(*primaryJobs.toTypedArray())
        } finally {
            audioCaptureJob.cancelAndJoin()
            audioQueue.close()
            audioWriter.cancelAndJoin()
            frameQueue?.close()
            encoderErrors.close()
            if (useWebRtc) {
                webRtcTransport?.stop()
                webRtcTransport = null
            } else {
                cameraController.stop()
                encoder.stop()
            }
        }
    }

    private suspend fun handleInboundFrame(signaling: SignalingTransport, frame: ProtocolFrame) {
        when (frame.type) {
            ProtocolFrameType.PING -> signaling.send(
                ProtocolFrame(ProtocolFrameType.PONG, payload = frame.payload),
            )
            ProtocolFrameType.CONTROL -> {
                val control = json.decodeFromString<WireControl>(frame.payload.decodeToString())
                when (control.type) {
                    "request_keyframe" -> encoder.requestKeyFrame()
                    "set_bitrate" -> control.bitrateKbps?.coerceIn(500, 20_000)?.let {
                        requestedBitrateKbps = it
                        encoder.setBitrateKbps(it)
                    }
                    "stop" -> stopByUser()
                    "switch_camera" -> control.cameraId?.let(::switchCameraFromDesktop) ?: switchToNextCamera()
                    "set_torch" -> {
                        val enabled = control.torchEnabled ?: false
                        if (!cameraController.setTorch(enabled)) {
                            signaling.send(
                                ProtocolFrame(
                                    type = ProtocolFrameType.ERROR,
                                    payload = json.encodeToString(
                                        WireError(
                                            code = "TORCH_UNAVAILABLE",
                                            message = "Seçili kamera flaş/torch kullanımını desteklemiyor.",
                                            retryable = false,
                                        ),
                                    ).encodeToByteArray(),
                                ),
                            )
                        }
                    }
                    "set_microphone" -> {
                        val enabled = control.microphoneEnabled ?: false
                        if (enabled && !microphoneForegroundTypeActive) {
                            signaling.send(
                                ProtocolFrame(
                                    type = ProtocolFrameType.ERROR,
                                    payload = json.encodeToString(
                                        WireError(
                                            code = "MICROPHONE_PERMISSION_REQUIRED",
                                            message = "Mikrofonu Android uygulamasında yayın başlamadan önce etkinleştirin.",
                                            retryable = false,
                                        ),
                                    ).encodeToByteArray(),
                                ),
                            )
                        } else {
                            microphoneEnabled.value = enabled
                            pairingStore.load()?.let { updateNotification(it, "Yayın aktif") }
                        }
                    }
                }
            }
            ProtocolFrameType.SDP_ANSWER -> webRtcTransport?.onRemoteAnswer(WebRtcSignalingCodec.decodeSdp(frame).sdp)
            ProtocolFrameType.ICE_CANDIDATE -> webRtcTransport?.onRemoteIceCandidate(WebRtcSignalingCodec.decodeIceCandidate(frame))
            ProtocolFrameType.END -> error("Desktop ended stream")
            else -> Unit
        }
    }

    private suspend fun sendTelemetry(signaling: SignalingTransport) {
        val snapshot = telemetryMonitor.snapshot.value
        val sessionSnapshot = metrics.snapshot()
        signaling.send(
            ProtocolFrame(
                type = ProtocolFrameType.TELEMETRY,
                payload = json.encodeToString(
                    WireTelemetry(
                        batteryPercent = snapshot.batteryPercent,
                        charging = snapshot.charging,
                        thermalStatus = snapshot.status.name,
                        thermalHeadroom = snapshot.headroom,
                        powerSaveMode = snapshot.powerSaveMode,
                        encodedFrames = sessionSnapshot.encodedFrames,
                        droppedFrames = sessionSnapshot.droppedFrames,
                        reconnectAttempt = sessionSnapshot.reconnectAttempt,
                    ),
                ).encodeToByteArray(),
            ),
        )
    }

    private fun publishStreamingState(pairing: PairedComputer) {
        val sessionSnapshot = metrics.snapshot()
        StreamingServiceStateStore.update(
            StreamingServiceState.Streaming(
                pairing.computerName,
                requestedCameraId,
                requestedProfile.size.width,
                requestedProfile.size.height,
                requestedProfile.fps,
                sessionSnapshot.encodedFrames,
                sessionSnapshot.droppedFrames,
            ),
        )
    }

    private fun applyThermalPolicy(snapshot: ThermalSnapshot) {
        val decision = ThermalPolicy.evaluate(snapshot)
        if (decision.stopImmediately && !safetyStopped) {
            stopForThermalSafety(snapshot)
            return
        }
        val gracePeriodSeconds = decision.stopGracePeriodSeconds
        if (gracePeriodSeconds != null && criticalStopJob?.isActive != true) {
            criticalStopJob = serviceScope.launch {
                delay(gracePeriodSeconds * 1_000L)
                val latest = telemetryMonitor.snapshot.value
                if (ThermalPolicy.evaluate(latest).stopGracePeriodSeconds != null) {
                    stopForThermalSafety(latest)
                }
            }
        } else if (gracePeriodSeconds == null) {
            criticalStopJob?.cancel()
            criticalStopJob = null
        }
        val thermalBitrate = (requestedBitrateKbps * decision.bitrateScale).toInt()
        if (thermalBitrate > 0) encoder.setBitrateKbps(thermalBitrate)
        val maxHeight = decision.maximumHeight
        val maxFps = decision.maximumFps
        val fallback = fallbackProfile
        val profileExceedsLimit = (maxHeight != null && requestedProfile.size.height > maxHeight) ||
            (maxFps != null && requestedProfile.fps > maxFps)
        if (profileExceedsLimit && fallback != null &&
            (maxHeight == null || fallback.size.height <= maxHeight) &&
            (maxFps == null || fallback.fps <= maxFps)
        ) {
            requestedProfile = fallback
            restartSession()
        }
    }

    private fun stopForThermalSafety(snapshot: ThermalSnapshot) {
        if (safetyStopped) return
        safetyStopped = true
        criticalStopJob?.cancel()
        criticalStopJob = null
        StreamingServiceStateStore.update(
            StreamingServiceState.SafetyStopped("Telefon termal güvenlik nedeniyle yayını durdurdu: ${snapshot.status}"),
        )
        activeTransport?.close()
        webRtcTransport?.stop()
        sessionJob?.cancel()
        encoder.stop()
        releaseWakeLock()
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun switchToNextCamera() {
        val systemIds = getSystemService(CameraManager::class.java).cameraIdList.toSet()
        val ids = allowedCameraIds.filter { it in systemIds }
        if (ids.size < 2) return
        val currentIndex = ids.indexOf(requestedCameraId).takeIf { it >= 0 } ?: 0
        requestedCameraId = ids[(currentIndex + 1) % ids.size]
        restartSession()
    }

    private fun switchCameraFromDesktop(cameraId: String) {
        if (cameraId !in allowedCameraIds ||
            cameraId !in getSystemService(CameraManager::class.java).cameraIdList
        ) return
        requestedCameraId = cameraId
        restartSession()
    }

    private fun restartSession() {
        val previous = sessionJob
        activeTransport?.close()
        webRtcTransport?.stop()
        previous?.cancel()
        val pairing = pairingStore.load() ?: return
        sessionJob = serviceScope.launch {
            previous?.join()
            if (!userStopped && !safetyStopped) runReconnectLoop(pairing)
        }
    }

    private fun requestQueueRecoveryKeyFrame() {
        val now = System.nanoTime()
        val previous = lastQueueRecoveryNanos.get()
        if (now - previous < QUEUE_RECOVERY_INTERVAL_NANOS) return
        if (lastQueueRecoveryNanos.compareAndSet(previous, now)) encoder.requestKeyFrame()
    }

    private fun toggleMicrophoneFromNotification() {
        if (!microphoneForegroundTypeActive) return
        microphoneEnabled.value = !microphoneEnabled.value
        pairingStore.load()?.let { updateNotification(it, "Yayın aktif") }
    }

    private fun stopByUser() {
        userStopped = true
        criticalStopJob?.cancel()
        criticalStopJob = null
        sessionJob?.cancel()
        activeTransport?.close()
        webRtcTransport?.stop()
        releaseWakeLock()
        StreamingServiceStateStore.update(StreamingServiceState.Idle)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun buildNotification(pairing: PairedComputer, status: String): Notification {
        val stopIntent = PendingIntent.getService(
            this,
            1,
            Intent(this, CameraStreamingService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val switchIntent = PendingIntent.getService(
            this,
            2,
            Intent(this, CameraStreamingService::class.java).setAction(ACTION_SWITCH_CAMERA),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val microphoneIntent = PendingIntent.getService(
            this,
            3,
            Intent(this, CameraStreamingService::class.java).setAction(ACTION_TOGGLE_MICROPHONE),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        return NotificationCompat.Builder(this, NOTIFICATION_CHANNEL_ID)
            .setSmallIcon(android.R.drawable.presence_video_online)
            .setContentTitle("Telefon kamerası webcam olarak kullanılıyor")
            .setContentText("${pairing.computerName} · Kamera $requestedCameraId · ${requestedProfile.size} ${requestedProfile.fps} FPS · Mikrofon ${if (microphoneEnabled.value) "açık" else "kapalı"} · $status")
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .addAction(0, "Kamera değiştir", switchIntent)
            .apply {
                if (microphoneForegroundTypeActive) {
                    addAction(0, if (microphoneEnabled.value) "Mikrofonu kapat" else "Mikrofonu aç", microphoneIntent)
                }
            }
            .addAction(0, "Durdur", stopIntent)
            .build()
    }

    private fun updateNotification(pairing: PairedComputer, status: String) {
        getSystemService(NotificationManager::class.java).notify(
            NOTIFICATION_ID,
            buildNotification(pairing, status),
        )
    }

    private fun createNotificationChannel() {
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(
                NOTIFICATION_CHANNEL_ID,
                "PhoneCam yayın durumu",
                NotificationManager.IMPORTANCE_LOW,
            ),
        )
    }

    private fun acquireWakeLock() {
        if (wakeLock?.isHeld == true) return
        wakeLock = getSystemService(PowerManager::class.java)
            .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "PhoneCamPro::Streaming")
            .apply { setReferenceCounted(false); acquire(MAX_WAKE_LOCK_MILLIS) }
    }

    private fun releaseWakeLock() {
        wakeLock?.takeIf { it.isHeld }?.release()
        wakeLock = null
    }

    companion object {
        const val ACTION_START = "com.phonecam.pro.action.START_STREAM"
        const val ACTION_STOP = "com.phonecam.pro.action.STOP_STREAM"
        const val ACTION_SWITCH_CAMERA = "com.phonecam.pro.action.SWITCH_CAMERA"
        const val ACTION_TOGGLE_MICROPHONE = "com.phonecam.pro.action.TOGGLE_MICROPHONE"
        const val EXTRA_CAMERA_ID = "camera_id"
        const val EXTRA_WIDTH = "width"
        const val EXTRA_HEIGHT = "height"
        const val EXTRA_FPS = "fps"
        const val EXTRA_BITRATE_KBPS = "bitrate_kbps"
        const val EXTRA_USE_WEBRTC = "use_webrtc"
        const val EXTRA_MICROPHONE_ENABLED = "microphone_enabled"
        const val EXTRA_ALLOWED_CAMERA_IDS = "allowed_camera_ids"
        const val EXTRA_FALLBACK_WIDTH = "fallback_width"
        const val EXTRA_FALLBACK_HEIGHT = "fallback_height"
        const val EXTRA_FALLBACK_FPS = "fallback_fps"
        private const val NOTIFICATION_CHANNEL_ID = "phonecam_streaming"
        private const val NOTIFICATION_ID = 4101
        private const val VIDEO_QUEUE_CAPACITY = 8
        private const val AUDIO_QUEUE_CAPACITY = 8
        private const val QUEUE_RECOVERY_INTERVAL_NANOS = 1_000_000_000L
        private const val TELEMETRY_INTERVAL_MILLIS = 2_000L
        private const val MAX_WAKE_LOCK_MILLIS = 8 * 60 * 60 * 1_000L
        private val RECONNECT_DELAYS_SECONDS = intArrayOf(1, 2, 5, 10, 30)
    }
}
