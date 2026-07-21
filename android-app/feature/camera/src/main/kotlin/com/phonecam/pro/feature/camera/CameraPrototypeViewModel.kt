package com.phonecam.pro.feature.camera

import android.app.Application
import android.annotation.SuppressLint
import android.graphics.SurfaceTexture
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.phonecam.pro.core.common.CameraAvailability
import com.phonecam.pro.core.common.CameraDescriptor
import com.phonecam.pro.core.common.CameraFacing
import com.phonecam.pro.core.common.ThermalDecision
import com.phonecam.pro.core.common.ThermalPolicy
import com.phonecam.pro.core.common.ThermalSnapshot
import com.phonecam.pro.core.common.ThermalStatus
import com.phonecam.pro.core.common.VideoProfile
import com.phonecam.pro.core.common.VideoProfileResolver
import com.phonecam.pro.core.media.AndroidCameraCatalog
import com.phonecam.pro.core.media.CameraPreviewController
import com.phonecam.pro.core.media.H264EncoderCapabilities
import com.phonecam.pro.core.media.PreviewState
import com.phonecam.pro.core.security.PairedComputer
import com.phonecam.pro.core.security.PairedComputerStore
import com.phonecam.pro.core.security.PairingClient
import com.phonecam.pro.core.telemetry.AndroidTelemetryMonitor
import com.phonecam.pro.service.streaming.StreamingServiceContract
import com.phonecam.pro.service.streaming.StreamingServiceState
import com.phonecam.pro.service.streaming.StreamingServiceStateStore
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch

data class CameraPrototypeUiState(
    val loading: Boolean = false,
    val cameras: List<CameraDescriptor> = emptyList(),
    val selectedCameraId: String? = null,
    val availableProfiles: List<VideoProfile> = emptyList(),
    val selectedProfile: VideoProfile? = null,
    val previewState: PreviewState = PreviewState.Idle,
    val thermalSnapshot: ThermalSnapshot = ThermalSnapshot(
        status = ThermalStatus.UNKNOWN,
        headroom = null,
        batteryPercent = null,
        charging = false,
        powerSaveMode = false,
    ),
    val thermalDecision: ThermalDecision = ThermalPolicy.evaluate(
        ThermalSnapshot(ThermalStatus.UNKNOWN, null, null, false, false),
    ),
    val errorMessage: String? = null,
    val pairedComputer: PairedComputer? = null,
    val pairingInProgress: Boolean = false,
    val streamingServiceState: StreamingServiceState = StreamingServiceState.Idle,
    val microphoneEnabled: Boolean = false,
    val useWebRtc: Boolean = false,
)

/** Coordinates the local-only Phase 2 camera prototype. */
class CameraPrototypeViewModel(application: Application) : AndroidViewModel(application) {
    private val catalog = AndroidCameraCatalog(application)
    private val previewController = CameraPreviewController(application)
    private val telemetryMonitor = AndroidTelemetryMonitor(application)
    private val pairingStore = PairedComputerStore(application)
    private val pairingClient = PairingClient(pairingStore)
    private val model = MutableStateFlow(CameraPrototypeUiState(pairedComputer = pairingStore.load()))
    private var previewTexture: SurfaceTexture? = null
    private var permissionGranted = false
    private var previewJob: Job? = null

    val uiState: StateFlow<CameraPrototypeUiState> = combine(
        model,
        previewController.state,
        telemetryMonitor.snapshot,
        StreamingServiceStateStore.state,
    ) { current, preview, thermal, streamingServiceState ->
        current.copy(
            previewState = preview,
            thermalSnapshot = thermal,
            thermalDecision = ThermalPolicy.evaluate(thermal),
            streamingServiceState = streamingServiceState,
        )
    }.stateIn(viewModelScope, SharingStarted.Eagerly, model.value)

    init {
        viewModelScope.launch {
            telemetryMonitor.snapshot.collect { snapshot ->
                applyImmediateThermalProtection(snapshot)
            }
        }
    }

    fun onCameraPermissionGranted() {
        if (permissionGranted) return
        permissionGranted = true
        telemetryMonitor.start()
        refreshCameras()
    }

    @SuppressLint("MissingPermission")
    fun refreshCameras() {
        if (!permissionGranted) return
        viewModelScope.launch {
            model.value = model.value.copy(loading = true, errorMessage = null)
            previewJob?.cancel()
            previewController.stop()
            try {
                val cameras = catalog.discover(probeOpenability = true)
                val selected = chooseInitialCamera(cameras)
                val profiles = selected?.let(::supportedProfiles).orEmpty()
                model.value = model.value.copy(
                    loading = false,
                    cameras = cameras,
                    selectedCameraId = selected?.id,
                    availableProfiles = profiles,
                    selectedProfile = profiles.maxByOrNull { it.size.pixels },
                    errorMessage = if (cameras.isEmpty()) "Android kullanılabilir kamera bildirmedi." else null,
                )
                startSelectedPreviewIfReady()
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (_: SecurityException) {
                model.value = model.value.copy(
                    loading = false,
                    errorMessage = "Kamera izni kaldırıldı.",
                )
            } catch (throwable: Throwable) {
                model.value = model.value.copy(
                    loading = false,
                    errorMessage = "Kamera özellikleri okunamadı (${throwable::class.java.simpleName}).",
                )
            }
        }
    }

    fun selectCamera(cameraId: String) {
        val camera = model.value.cameras.firstOrNull { it.id == cameraId } ?: return
        if (camera.availability != CameraAvailability.AVAILABLE) return
        val profiles = supportedProfiles(camera)
        if (profiles.isEmpty()) {
            model.value = model.value.copy(
                errorMessage = "Bu kamera ve H.264 encoder için doğrulanmış 720p/1080p profili bulunamadı.",
            )
            return
        }
        model.value = model.value.copy(
            selectedCameraId = cameraId,
            availableProfiles = profiles,
            selectedProfile = profiles.maxByOrNull { it.size.pixels },
            errorMessage = null,
        )
        startSelectedPreviewIfReady()
    }

    fun selectProfile(profile: VideoProfile) {
        if (profile !in model.value.availableProfiles) return
        model.value = model.value.copy(selectedProfile = profile, errorMessage = null)
        startSelectedPreviewIfReady()
    }

    fun onPreviewSurfaceAvailable(surfaceTexture: SurfaceTexture) {
        previewTexture = surfaceTexture
        startSelectedPreviewIfReady()
    }

    fun onPreviewSurfaceDestroyed(surfaceTexture: SurfaceTexture) {
        if (previewTexture === surfaceTexture) previewTexture = null
        previewJob?.cancel()
        viewModelScope.launch { previewController.stop() }
    }

    fun onForeground() {
        if (permissionGranted && StreamingServiceStateStore.state.value.cameraIsAvailableForPreview()) {
            startSelectedPreviewIfReady()
        }
    }

    fun onBackground() {
        previewJob?.cancel()
        previewJob = viewModelScope.launch { previewController.stop() }
    }

    @SuppressLint("MissingPermission")
    private fun startSelectedPreviewIfReady() {
        if (!StreamingServiceStateStore.state.value.cameraIsAvailableForPreview()) return
        val texture = previewTexture ?: return
        val cameraId = model.value.selectedCameraId ?: return
        val profile = model.value.selectedProfile ?: return
        if (ThermalPolicy.evaluate(telemetryMonitor.snapshot.value).stopImmediately) return
        previewJob?.cancel()
        previewJob = viewModelScope.launch {
            previewController.start(cameraId, texture, profile)
        }
    }

    fun pairWithQr(rawQrValue: String) {
        if (rawQrValue.isBlank() || model.value.pairingInProgress) return
        viewModelScope.launch {
            model.value = model.value.copy(pairingInProgress = true, errorMessage = null)
            try {
                val pairing = pairingClient.pair(rawQrValue)
                model.value = model.value.copy(
                    pairedComputer = pairing,
                    pairingInProgress = false,
                    errorMessage = null,
                )
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (throwable: Throwable) {
                model.value = model.value.copy(
                    pairingInProgress = false,
                    errorMessage = throwable.message ?: "Bilgisayar eşleştirilemedi.",
                )
            }
        }
    }

    fun forgetComputer() {
        StreamingServiceContract.stop(getApplication())
        pairingStore.clear()
        model.value = model.value.copy(pairedComputer = null)
    }

    fun startStreaming() {
        val cameraId = model.value.selectedCameraId ?: return
        val profile = model.value.selectedProfile ?: return
        if (model.value.pairedComputer == null) {
            model.value = model.value.copy(errorMessage = "Önce bilgisayarı QR kodla eşleştirin.")
            return
        }
        val fallback = model.value.availableProfiles
            .filter { it != profile }
            .filter { it.size.height <= profile.size.height && it.fps <= 30 }
            .maxWithOrNull(compareBy<VideoProfile> { it.size.pixels }.thenBy { it.fps })
        val allowedCameraIds = model.value.cameras
            .filter { it.availability == CameraAvailability.AVAILABLE }
            .filter {
                val profiles = supportedProfiles(it)
                profile in profiles && (fallback == null || fallback in profiles)
            }
            .map { it.id }
        previewJob?.cancel()
        previewJob = viewModelScope.launch {
            previewController.stop()
            StreamingServiceContract.start(
                getApplication(),
                cameraId,
                profile,
                fallback,
                allowedCameraIds,
                model.value.microphoneEnabled,
                useWebRtc = model.value.useWebRtc,
            )
        }
    }

    fun setMicrophoneEnabled(enabled: Boolean) {
        model.value = model.value.copy(microphoneEnabled = enabled, errorMessage = null)
    }

    fun setUseWebRtc(enabled: Boolean) {
        model.value = model.value.copy(useWebRtc = enabled, errorMessage = null)
    }

    fun stopStreaming() {
        StreamingServiceContract.stop(getApplication())
        startSelectedPreviewIfReady()
    }

    private fun applyImmediateThermalProtection(snapshot: ThermalSnapshot) {
        val decision = ThermalPolicy.evaluate(snapshot)
        if (decision.stopImmediately) {
            previewJob?.cancel()
            previewJob = viewModelScope.launch { previewController.stop() }
            return
        }
        val maximumHeight = decision.maximumHeight ?: Int.MAX_VALUE
        val maximumFps = decision.maximumFps ?: Int.MAX_VALUE
        val selected = model.value.selectedProfile ?: return
        if (selected.size.height <= maximumHeight && selected.fps <= maximumFps) return
        val safer = model.value.availableProfiles
            .filter { it.size.height <= maximumHeight }
            .filter { it.fps <= maximumFps }
            .maxWithOrNull(compareBy<VideoProfile> { it.size.pixels }.thenBy { it.fps })
            ?: return
        model.value = model.value.copy(selectedProfile = safer)
        startSelectedPreviewIfReady()
    }

    private fun chooseInitialCamera(cameras: List<CameraDescriptor>): CameraDescriptor? = cameras
        .asSequence()
        .filter { it.availability == CameraAvailability.AVAILABLE }
        .filter { supportedProfiles(it).isNotEmpty() }
        .sortedWith(
            compareBy<CameraDescriptor> {
                when (it.facing) {
                    CameraFacing.BACK -> 0
                    CameraFacing.FRONT -> 1
                    else -> 2
                }
            }.thenBy { it.id },
        )
        .firstOrNull()

    private fun supportedProfiles(camera: CameraDescriptor): List<VideoProfile> =
        VideoProfileResolver.resolveMvpProfiles(camera).filter(H264EncoderCapabilities::supports)

    override fun onCleared() {
        previewController.shutdown()
        telemetryMonitor.close()
        catalog.close()
        super.onCleared()
    }
}

private fun StreamingServiceState.cameraIsAvailableForPreview(): Boolean = when (this) {
    StreamingServiceState.Idle,
    is StreamingServiceState.Error,
    is StreamingServiceState.SafetyStopped,
    -> true
    else -> false
}
