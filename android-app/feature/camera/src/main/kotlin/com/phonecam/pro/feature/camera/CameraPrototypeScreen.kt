package com.phonecam.pro.feature.camera

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.SurfaceTexture
import android.os.Build
import android.provider.Settings
import android.view.TextureView
import android.view.ViewGroup
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.viewmodel.compose.viewModel
import com.phonecam.pro.core.common.CameraAvailability
import com.phonecam.pro.core.common.CameraDescriptor
import com.phonecam.pro.core.common.ThermalSnapshot
import com.phonecam.pro.core.common.VideoProfile
import com.phonecam.pro.core.media.PreviewState
import com.phonecam.pro.service.streaming.StreamingServiceState
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import java.util.Locale

private const val TETHER_SETTINGS_ACTION = "android.settings.TETHER_SETTINGS"

@Composable
fun CameraPrototypeRoute(viewModel: CameraPrototypeViewModel = viewModel()) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    var permissionGranted by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) ==
                PackageManager.PERMISSION_GRANTED,
        )
    }
    val permissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { granted -> permissionGranted = granted }
    val notificationPermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { }
    val microphonePermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission(),
    ) { granted -> viewModel.setMicrophoneEnabled(granted) }
    val qrScanner = rememberLauncherForActivityResult(ScanContract()) { result ->
        result.contents?.let(viewModel::pairWithQr)
    }

    LaunchedEffect(permissionGranted) {
        if (permissionGranted) viewModel.onCameraPermissionGranted()
    }
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            when (event) {
                Lifecycle.Event.ON_RESUME -> viewModel.onForeground()
                Lifecycle.Event.ON_STOP -> viewModel.onBackground()
                else -> Unit
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose {
            lifecycleOwner.lifecycle.removeObserver(observer)
            viewModel.onBackground()
        }
    }

    if (!permissionGranted) {
        PermissionRequest(onRequest = { permissionLauncher.launch(Manifest.permission.CAMERA) })
    } else {
        CameraPrototypeScreen(
            state = state,
            onRefresh = viewModel::refreshCameras,
            onCameraSelected = viewModel::selectCamera,
            onProfileSelected = viewModel::selectProfile,
            onSurfaceAvailable = viewModel::onPreviewSurfaceAvailable,
            onSurfaceDestroyed = viewModel::onPreviewSurfaceDestroyed,
            onPair = {
                qrScanner.launch(
                    ScanOptions()
                        .setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                        .setPrompt("PhoneCam Pro bilgisayar QR kodunu tarayın")
                        .setBeepEnabled(false)
                        .setOrientationLocked(false),
                )
            },
            onForgetComputer = viewModel::forgetComputer,
            onStartStreaming = {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                    ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
                    PackageManager.PERMISSION_GRANTED
                ) {
                    notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                }
                viewModel.startStreaming()
            },
            onStopStreaming = viewModel::stopStreaming,
            onMicrophoneToggle = {
                if (state.microphoneEnabled) {
                    viewModel.setMicrophoneEnabled(false)
                } else if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                    PackageManager.PERMISSION_GRANTED
                ) {
                    viewModel.setMicrophoneEnabled(true)
                } else {
                    microphonePermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
                }
            },
            onWebRtcToggle = { viewModel.setUseWebRtc(!state.useWebRtc) },
            onOpenUsbSettings = {
                runCatching {
                    context.startActivity(Intent(TETHER_SETTINGS_ACTION))
                }.onFailure {
                    context.startActivity(Intent(Settings.ACTION_WIRELESS_SETTINGS))
                }
            },
        )
    }
}

@Composable
private fun PermissionRequest(onRequest: () -> Unit) {
    Box(Modifier.fillMaxSize().padding(24.dp), contentAlignment = Alignment.Center) {
        Card {
            Column(
                modifier = Modifier.padding(24.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                Text("Kamera izni gerekli", style = MaterialTheme.typography.headlineSmall)
                Text("PhoneCam Pro yalnız siz bu ekranda izin verdikten sonra yerel önizlemeyi başlatır.")
                Button(onClick = onRequest) { Text("Kamera izni ver") }
            }
        }
    }
}

@Composable
private fun CameraPrototypeScreen(
    state: CameraPrototypeUiState,
    onRefresh: () -> Unit,
    onCameraSelected: (String) -> Unit,
    onProfileSelected: (VideoProfile) -> Unit,
    onSurfaceAvailable: (SurfaceTexture) -> Unit,
    onSurfaceDestroyed: (SurfaceTexture) -> Unit,
    onPair: () -> Unit,
    onForgetComputer: () -> Unit,
    onStartStreaming: () -> Unit,
    onStopStreaming: () -> Unit,
    onMicrophoneToggle: () -> Unit,
    onOpenUsbSettings: () -> Unit,
    onWebRtcToggle: () -> Unit,
) {
    Scaffold { contentPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(contentPadding)
                .verticalScroll(rememberScrollState())
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column {
                    Text("PhoneCam Pro", style = MaterialTheme.typography.headlineSmall)
                    Text("Güvenli Wi-Fi ve USB bağlantısı", style = MaterialTheme.typography.bodySmall)
                }
                OutlinedButton(onClick = onRefresh, enabled = !state.loading) { Text("Yenile") }
            }

            ThermalCard(state.thermalSnapshot)
            PairingAndStreamingCard(
                state = state,
                onPair = onPair,
                onForgetComputer = onForgetComputer,
                onStartStreaming = onStartStreaming,
                onStopStreaming = onStopStreaming,
                onMicrophoneToggle = onMicrophoneToggle,
                onOpenUsbSettings = onOpenUsbSettings,
                onWebRtcToggle = onWebRtcToggle,
            )

            state.errorMessage?.let {
                Card(colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer)) {
                    Text(it, Modifier.padding(12.dp), color = MaterialTheme.colorScheme.onErrorContainer)
                }
            }

            PreviewCard(
                state.previewState,
                state.selectedProfile,
                streaming = state.streamingServiceState is StreamingServiceState.Connecting ||
                    state.streamingServiceState is StreamingServiceState.Streaming ||
                    state.streamingServiceState is StreamingServiceState.Reconnecting,
                onSurfaceAvailable,
                onSurfaceDestroyed,
            )

            if (state.loading) {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    CircularProgressIndicator(modifier = Modifier.height(24.dp))
                    Text("Kameralar gerçekten açılıp kapatılarak doğrulanıyor…")
                }
            }

            Text("Kameralar", style = MaterialTheme.typography.titleLarge)
            state.cameras.forEach { camera ->
                CameraCard(
                    camera = camera,
                    selected = camera.id == state.selectedCameraId,
                    onSelect = { onCameraSelected(camera.id) },
                )
            }

            Text("Doğrulanmış MVP profilleri", style = MaterialTheme.typography.titleMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                state.availableProfiles.forEach { profile ->
                    OutlinedButton(
                        onClick = { onProfileSelected(profile) },
                        enabled = profile != state.selectedProfile,
                    ) {
                        Text("${profile.size} · ${profile.fps} FPS")
                    }
                }
            }
            Text(
                "Celsius sıcaklık değeri tahmin edilmez. Yayın kamera foreground service ve görünür bildirimle çalışır.",
                style = MaterialTheme.typography.bodySmall,
            )
            Spacer(Modifier.height(24.dp))
        }
    }
}

@Composable
private fun PairingAndStreamingCard(
    state: CameraPrototypeUiState,
    onPair: () -> Unit,
    onForgetComputer: () -> Unit,
    onStartStreaming: () -> Unit,
    onStopStreaming: () -> Unit,
    onMicrophoneToggle: () -> Unit,
    onOpenUsbSettings: () -> Unit,
    onWebRtcToggle: () -> Unit,
) {
    val streamActive = state.streamingServiceState !is StreamingServiceState.Idle &&
        state.streamingServiceState !is StreamingServiceState.Error &&
        state.streamingServiceState !is StreamingServiceState.SafetyStopped
    var showScreenOffHelp by remember { mutableStateOf(false) }
    Card {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("Bilgisayar ve yayın", style = MaterialTheme.typography.titleMedium)
            Text(
                state.pairedComputer?.let { "Eşleşti: ${it.computerName}" }
                    ?: "Henüz bilgisayar eşleştirilmedi",
            )
            Text(state.streamingServiceState.displayText(), style = MaterialTheme.typography.bodySmall)
            OutlinedButton(onClick = onMicrophoneToggle, enabled = !streamActive) {
                Text(if (state.microphoneEnabled) "Telefon mikrofonu: açık" else "Telefon mikrofonu: kapalı")
            }
            OutlinedButton(onClick = onOpenUsbSettings, enabled = !streamActive) {
                Text("USB tethering ayarını aç")
            }
            OutlinedButton(onClick = onWebRtcToggle, enabled = !streamActive) {
                Text(if (state.useWebRtc) "Transport: WebRTC (deneysel)" else "Transport: PCP1/TCP (varsayılan)")
            }
            if (state.useWebRtc) {
                Text(
                    "Deneysel: video WebRTC üzerinden gidecek, ses hâlâ eski yoldan. " +
                        "Sorun yaşarsan kapat, eski yol her zaman çalışır.",
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            Text(
                "Kablolu kullanım: USB kablosunu takın, USB tethering'i açın; bilgisayarda adaptörleri " +
                    "yenileyip USB satırını seçin ve yeni QR kodunu tarayın. ADB gerekmez.",
                style = MaterialTheme.typography.bodySmall,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (state.pairedComputer == null) {
                    Button(onClick = onPair, enabled = !state.pairingInProgress) {
                        Text(if (state.pairingInProgress) "Eşleştiriliyor…" else "QR ile eşleştir")
                    }
                } else {
                    OutlinedButton(onClick = onForgetComputer, enabled = !streamActive) {
                        Text("Eşleşmeyi sil")
                    }
                    if (streamActive) {
                        Button(onClick = onStopStreaming) { Text("Webcam'i durdur") }
                    } else {
                        Button(
                            onClick = onStartStreaming,
                            enabled = state.selectedProfile != null,
                        ) { Text("Webcam'i başlat") }
                    }
                }
            }
            if (streamActive) {
                OutlinedButton(onClick = { showScreenOffHelp = !showScreenOffHelp }) {
                    Text("Ekranı kapat")
                }
                if (showScreenOffHelp) {
                    Text(
                        "Android uygulamaların ekranı doğrudan kilitlemesine izin vermez. " +
                            "Yayın bildirimi göründükten sonra güç tuşuyla ekranı güvenle kapatabilirsiniz.",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
        }
    }
}

@Composable
private fun PreviewCard(
    previewState: PreviewState,
    profile: VideoProfile?,
    streaming: Boolean,
    onSurfaceAvailable: (SurfaceTexture) -> Unit,
    onSurfaceDestroyed: (SurfaceTexture) -> Unit,
) {
    Card {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                if (streaming) "Yayın PC'ye gönderiliyor" else previewState.displayText(),
                style = MaterialTheme.typography.titleMedium,
            )
            val previewModifier = Modifier
                    .fillMaxWidth()
                    .aspectRatio(profile?.let { it.size.width.toFloat() / it.size.height } ?: (16f / 9f))
                    .background(Color.Black, RoundedCornerShape(8.dp))
            if (streaming) {
                Box(previewModifier, contentAlignment = Alignment.Center) {
                    Text(
                        "Yerel önizleme MVP yayın oturumu sırasında duraklatılır. " +
                            "Canlı görüntüyü Windows uygulamasından izleyin.",
                        modifier = Modifier.padding(24.dp),
                        color = Color.White,
                    )
                }
            } else {
                AndroidView(
                    modifier = previewModifier,
                    factory = { context ->
                        TextureView(context).apply {
                            layoutParams = ViewGroup.LayoutParams(
                                ViewGroup.LayoutParams.MATCH_PARENT,
                                ViewGroup.LayoutParams.MATCH_PARENT,
                            )
                            surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                                override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) {
                                    onSurfaceAvailable(texture)
                                }

                                override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) = Unit

                                override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
                                    onSurfaceDestroyed(texture)
                                    return true
                                }

                                override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
                            }
                        }
                    },
                )
            }
        }
    }
}

@Composable
private fun ThermalCard(snapshot: ThermalSnapshot) {
    Card {
        Row(
            modifier = Modifier.fillMaxWidth().padding(12.dp),
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column {
                Text("Termal: ${snapshot.status}", style = MaterialTheme.typography.titleMedium)
                Text(
                    snapshot.headroom?.let { "Headroom: ${String.format(Locale.US, "%.2f", it)}" }
                        ?: "Headroom: desteklenmiyor",
                )
            }
            Column(horizontalAlignment = Alignment.End) {
                Text(snapshot.batteryPercent?.let { "Pil: %$it" } ?: "Pil: bilinmiyor")
                Text(if (snapshot.charging) "Şarj oluyor" else "Şarj olmuyor")
                if (snapshot.powerSaveMode) Text("Pil tasarrufu açık")
            }
        }
    }
}

@Composable
private fun CameraCard(camera: CameraDescriptor, selected: Boolean, onSelect: () -> Unit) {
    val selectable = camera.availability == CameraAvailability.AVAILABLE &&
        camera.outputCapabilities.isNotEmpty()
    Card(
        modifier = Modifier.fillMaxWidth().clickable(enabled = selectable, onClick = onSelect),
        colors = if (selected) {
            CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer)
        } else {
            CardDefaults.cardColors()
        },
    ) {
        Row(Modifier.padding(12.dp), verticalAlignment = Alignment.Top) {
            RadioButton(selected = selected, onClick = onSelect, enabled = selectable)
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Text(
                    camera.lensLabel.displayName + if (camera.lensLabelEstimated) " (tahmini)" else "",
                    style = MaterialTheme.typography.titleMedium,
                )
                Text("ID: ${camera.id} · ${camera.facing} · ${camera.hardwareLevel}")
                Text(
                    "${if (camera.isLogical) "Mantıksal" else "Tekil"} · " +
                        if (camera.isDirectlyExposed) "ayrı açılabilir" else "yalnız fiziksel alt lens",
                    style = MaterialTheme.typography.bodySmall,
                )
                Text(
                    "Odak: ${camera.focalLengthsMm.joinToString().ifEmpty { "bilinmiyor" }} mm · " +
                        "Zoom: ${String.format(Locale.US, "%.1f", camera.maxDigitalZoom)}×",
                    style = MaterialTheme.typography.bodySmall,
                )
                Text(
                    "AF ${yesNo(camera.controls.autoFocus)} · OIS ${yesNo(camera.controls.opticalStabilization)} · " +
                        "EIS ${yesNo(camera.controls.electronicStabilization)} · Torch ${yesNo(camera.controls.torch)}",
                    style = MaterialTheme.typography.bodySmall,
                )
                Text("Durum: ${camera.availability}", style = MaterialTheme.typography.bodySmall)
                camera.unavailableReason?.let {
                    Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}

private fun PreviewState.displayText(): String = when (this) {
    PreviewState.Idle -> "Önizleme bekliyor"
    is PreviewState.Starting -> "Kamera başlatılıyor: $cameraId"
    is PreviewState.Switching -> "Kamera değiştiriliyor: $fromCameraId → $toCameraId"
    is PreviewState.Streaming -> "Canlı önizleme · ${profile.size} · ${profile.fps} FPS"
    is PreviewState.Error -> "$userMessage [$technicalCause]"
}

private fun yesNo(value: Boolean): String = if (value) "var" else "yok"

private fun StreamingServiceState.displayText(): String = when (this) {
    StreamingServiceState.Idle -> "Yayın kapalı"
    is StreamingServiceState.Connecting -> "$computerName bilgisayarına bağlanıyor · deneme $attempt"
    is StreamingServiceState.Streaming ->
        "Yayın aktif · ${width}×$height · $fps FPS · frame $encodedFrames · drop $droppedFrames"
    is StreamingServiceState.Reconnecting -> "Bağlantı kesildi · $delaySeconds saniye sonra yeniden denenecek"
    is StreamingServiceState.SafetyStopped -> reason
    is StreamingServiceState.Error -> "$userMessage [$technicalCode]"
}
