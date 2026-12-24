package com.cesa028.pulsantpc.ui

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts.RequestPermission
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.zxing.BinaryBitmap
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.ReaderException
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import java.util.concurrent.Executors

/** @param onCode restituisce falso se il codice non è di PulsantPC */
@Composable
fun ScanScreen(onCode: (String) -> Boolean, onClose: () -> Unit) {
    val context = LocalContext.current
    fun granted() = ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED
    var allowed by remember { mutableStateOf(granted()) }
    val ask = rememberLauncherForActivityResult(RequestPermission()) { allowed = it }
    LaunchedEffect(Unit) { if (!allowed) ask.launch(Manifest.permission.CAMERA) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { allowed = granted() }

    var wrongCode by remember { mutableStateOf(false) }
    var cameraFailed by remember { mutableStateOf(false) }

    Box(Modifier.fillMaxSize().background(OnCamera.background)) {
        if (allowed && !cameraFailed) {
            Camera({ if (!onCode(it)) wrongCode = true }, { cameraFailed = true })
            Box(Modifier.align(Alignment.Center).size(264.dp).border(4.dp, OnCamera.frame, RoundedCornerShape(Radius.large)))
            Text(
                if (wrongCode) "Questo codice non è di PulsantPC. Inquadra quello mostrato sul PC." else "Inquadra il codice mostrato sul PC",
                Modifier.align(Alignment.BottomCenter).safeDrawingPadding().padding(Space.l)
                    .background(OnCamera.panel, MaterialTheme.shapes.medium).padding(horizontal = Space.m, vertical = Space.m),
                color = OnCamera.ink, textAlign = TextAlign.Center
            )
        } else {
            Column(Modifier.align(Alignment.Center).padding(Space.xl), Arrangement.spacedBy(Space.m), Alignment.CenterHorizontally) {
                Text(
                    if (cameraFailed) "La fotocamera non è disponibile. Torna indietro e scegli il PC dall'elenco."
                    else "Per leggere il codice serve la fotocamera. Le immagini non vengono salvate né inviate.",
                    color = OnCamera.ink, textAlign = TextAlign.Center, style = MaterialTheme.typography.bodyLarge
                )
                if (!cameraFailed) PrimaryButton("Apri le autorizzazioni", {
                    context.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null)))
                })
            }
        }
        FilledIconButton(
            onClose, Modifier.safeDrawingPadding().padding(Space.m).size(Sizes.touch), shape = CircleShape,
            colors = IconButtonDefaults.filledIconButtonColors(OnCamera.panel, OnCamera.ink)
        ) { Icon(Lucide.Close, "Chiudi") }
    }
}

@Composable
private fun Camera(onCode: (String) -> Unit, onFailure: () -> Unit) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    val report by rememberUpdatedState(onCode)
    val fail by rememberUpdatedState(onFailure)
    val view = remember { PreviewView(context) }
    DisposableEffect(owner) {
        val main = ContextCompat.getMainExecutor(context)
        val worker = Executors.newSingleThreadExecutor()
        val future = ProcessCameraProvider.getInstance(context)
        var provider: ProcessCameraProvider? = null
        var closed = false
        future.addListener({
            if (closed) return@addListener
            try {
                val camera = future.get().also { provider = it }
                val preview = Preview.Builder().build().apply { surfaceProvider = view.surfaceProvider }
                val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
                val reader = QRCodeReader()
                analysis.setAnalyzer(worker) { image -> image.use { reader.read(it) }?.let { text -> main.execute { if (!closed) report(text) } } }
                camera.unbindAll()
                camera.bindToLifecycle(owner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
            } catch (_: Exception) {
                fail() // nessuna fotocamera posteriore oppure già occupata
            }
        }, main)
        onDispose {
            closed = true
            provider?.unbindAll()
            worker.shutdown()
        }
    }
    AndroidView({ view }, Modifier.fillMaxSize())
}

private fun QRCodeReader.read(image: ImageProxy): String? {
    val plane = image.planes[0]
    val data = ByteArray(plane.buffer.remaining()).also { plane.buffer.get(it) }
    // L'ultima riga può essere più corta: si usa solo l'altezza coperta dai dati.
    val height = minOf(image.height, data.size / plane.rowStride)
    return try {
        decode(BinaryBitmap(HybridBinarizer(PlanarYUVLuminanceSource(data, plane.rowStride, height, 0, 0, image.width, height, false)))).text
    } catch (_: ReaderException) {
        null
    } finally {
        reset()
    }
}
