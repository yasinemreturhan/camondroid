package com.telekadraj.app

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import org.webrtc.RendererCommon
import org.webrtc.SurfaceViewRenderer

private val Background = Color(0xFF101114)
private val Accent = Color(0xFFFF7D4D)
private val OnAccent = Color(0xFF1D0D06)

class MainActivity : ComponentActivity() {
    private var pc by mutableStateOf<Computer?>(null)
    private var denied by mutableStateOf(false)
    private var afterPermission: () -> Unit = {}

    private val scanner = registerForActivityResult(ScanContract()) { result ->
        val text = result.contents ?: return@registerForActivityResult
        val scanned = Computer.fromQr(text)
        if (scanned == null) CameraService.message.value = R.string.not_ours
        else { CameraService.message.value = null; scanned.save(this); pc = scanned; CameraService.start(this) }
    }
    private val permissions = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        denied = !has(Manifest.permission.CAMERA)
        if (!denied) afterPermission()
    }
    private val microphone = registerForActivityResult(ActivityResultContracts.RequestPermission()) { if (it) CameraService.engine.value?.setMic(true) }

    private fun has(p: String) = checkSelfPermission(p) == PackageManager.PERMISSION_GRANTED

    private fun withCamera(action: () -> Unit) {
        afterPermission = action
        if (has(Manifest.permission.CAMERA)) return action()
        permissions.launch(listOfNotNull(Manifest.permission.CAMERA, Manifest.permission.POST_NOTIFICATIONS.takeIf { Build.VERSION.SDK_INT >= 33 }).toTypedArray())
    }

    private fun scan() = withCamera {
        scanner.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false).setPrompt(getString(R.string.scan_prompt)))
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge(SystemBarStyle.dark(android.graphics.Color.TRANSPARENT), SystemBarStyle.dark(android.graphics.Color.TRANSPARENT))
        pc = Computer.load(this)
        setContent {
            MaterialTheme(darkColorScheme(primary = Accent, onPrimary = OnAccent, background = Background, surface = Background)) {
                val engine by CameraService.engine.collectAsState()
                Box(Modifier.fillMaxSize().background(Background)) {
                    engine?.let { Live(it) } ?: Home()
                }
            }
        }
    }

    override fun onResume() { super.onResume(); pc = Computer.load(this); if (has(Manifest.permission.CAMERA)) denied = false }

    @Composable
    private fun Home() {
        val message by CameraService.message.collectAsState()
        val paired = (if (message == R.string.unpaired) null else pc)?.takeIf { it.token != null || it.key != null }
        Column(Modifier.fillMaxSize().safeDrawingPadding().verticalScroll(rememberScrollState()).padding(28.dp),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
            Text(if (paired == null) stringResource(R.string.welcome) else stringResource(R.string.ready, paired.name),
                color = Color.White, fontSize = 26.sp, lineHeight = 32.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
            Spacer(Modifier.height(12.dp))
            Text(stringResource(if (paired == null) R.string.welcome_text else R.string.ready_text), color = Color(0xFFB3B7C0), fontSize = 16.sp, textAlign = TextAlign.Center, modifier = Modifier.widthIn(max = 420.dp))
            (if (denied) R.string.need_camera else message)?.let {
                Spacer(Modifier.height(16.dp))
                Text(stringResource(it), color = Color(0xFFFFC46B), textAlign = TextAlign.Center)
            }
            Spacer(Modifier.height(28.dp))
            val big = Modifier.fillMaxWidth().widthIn(max = 420.dp).height(60.dp)
            when {
                denied -> Button(::openSettings, big) { Text(stringResource(R.string.open_settings), fontSize = 18.sp) }
                paired == null -> Button(::scan, big) { Text(stringResource(R.string.scan), fontSize = 18.sp) }
                else -> {
                    Button({ withCamera { CameraService.start(this@MainActivity) } }, big) { Text(stringResource(R.string.start), fontSize = 18.sp) }
                    Spacer(Modifier.height(8.dp))
                    TextButton(::scan) { Text(stringResource(R.string.other_pc)) }
                }
            }
        }
    }

    private fun openSettings() = startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null)))

    @OptIn(ExperimentalLayoutApi::class)
    @Composable
    private fun Live(engine: Engine) {
        val s by engine.state.collectAsState()
        var dim by remember { mutableStateOf(false) }
        DisposableEffect(dim) {
            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            window.attributes = window.attributes.apply { screenBrightness = if (dim) .01f else -1f }
            onDispose {
                window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                window.attributes = window.attributes.apply { screenBrightness = -1f }
            }
        }
        if (dim) {
            Box(Modifier.fillMaxSize().background(Color.Black).clickable { dim = false }, Alignment.Center) { Text(stringResource(R.string.dimmed), color = Color(0xFF777777)) }
            return
        }
        AndroidView({ context ->
            SurfaceViewRenderer(context).apply {
                init(engine.egl.eglBaseContext, null)
                setScalingType(RendererCommon.ScalingType.SCALE_ASPECT_FIT)
                engine.video.addSink(this)
            }
        }, Modifier.fillMaxSize(), onRelease = { if (CameraService.engine.value === engine) engine.video.removeSink(it); it.release() }, update = { it.setMirror(s.lens?.front == true) })

        Box(Modifier.fillMaxSize().safeDrawingPadding()) {
            val status = when {
                s.cameraBusy -> stringResource(R.string.camera_busy)
                s.link == Link.Searching -> stringResource(R.string.searching, s.pc)
                s.link == Link.Connecting -> stringResource(R.string.connecting, s.pc)
                s.hot -> stringResource(R.string.hot)
                else -> stringResource(R.string.live, s.pc)
            }
            Text(status, Modifier.align(Alignment.TopCenter).padding(12.dp).background(Color(0xB3000000), RoundedCornerShape(18.dp)).padding(14.dp, 7.dp),
                color = if (s.link == Link.Live && !s.hot && !s.cameraBusy) Color(0xFF6FE0A3) else Color(0xFFFFC46B), textAlign = TextAlign.Center)
            Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Brush.verticalGradient(listOf(Color.Transparent, Color(0xCC000000)))).padding(12.dp, 20.dp, 12.dp, 12.dp),
                horizontalAlignment = Alignment.CenterHorizontally) {
                if (s.zoomRange.endInclusive > s.zoomRange.start) {
                    val label = stringResource(R.string.zoom)
                    Slider(s.zoom, engine::setZoom, Modifier.widthIn(max = 420.dp).padding(horizontal = 12.dp).semantics { contentDescription = label }, valueRange = s.zoomRange)
                }
                if (s.lenses.size > 1) FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally)) {
                    s.lenses.forEach { l -> Chip(l.label, l == s.lens) { engine.setLens(l) } }
                }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally)) {
                    s.torch?.let { on -> Chip(stringResource(R.string.torch), on) { engine.setTorch(!on) } }
                    Chip(stringResource(R.string.mic), s.mic) {
                        if (s.mic || has(Manifest.permission.RECORD_AUDIO)) engine.setMic(!s.mic) else microphone.launch(Manifest.permission.RECORD_AUDIO)
                    }
                    if (s.link == Link.Live) {
                        Chip(stringResource(R.string.rotate), false) { engine.askRotate() }
                        Chip(stringResource(R.string.mirror), s.mirror) { engine.askMirror() }
                    }
                    Chip(stringResource(R.string.dim), false) { dim = true }
                    Chip(stringResource(R.string.stop), false, Color(0xFFB3372C)) { CameraService.stop(this@MainActivity) }
                }
            }
        }
    }

    @Composable
    private fun Chip(text: String, on: Boolean, color: Color = Color(0xE62B2E36), click: () -> Unit) =
        Button(click, colors = ButtonDefaults.buttonColors(if (on) Accent else color, if (on) OnAccent else Color.White)) { Text(text) }
}
