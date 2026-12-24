package com.cesa028.pulsantpc.ui

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.provider.Settings
import android.text.format.DateUtils
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import androidx.core.net.toUri
import com.cesa028.pulsantpc.BuildConfig
import com.cesa028.pulsantpc.Updates
import java.io.File

class UpdateActions(val check: () -> Unit, val download: () -> Unit, val cancel: () -> Unit, val install: () -> Unit)

/** Versione installata, controllo a mano e scaricamento. Niente si installa senza conferma. */
@Composable
fun UpdatePanel(updates: Updates, actions: UpdateActions, automatic: Boolean, onAutomatic: (Boolean) -> Unit) = Panel {
    val context = LocalContext.current
    Column(Modifier.padding(Space.m), Arrangement.spacedBy(Space.sm)) {
        Column(Modifier.semantics(mergeDescendants = true) { liveRegion = LiveRegionMode.Polite }) {
            Text("Versione ${BuildConfig.VERSION_NAME}", style = MaterialTheme.typography.titleMedium)
            Text(
                updates.message ?: if (updates.lastCheck == 0L) "Mai controllato" else "Ultimo controllo: " + DateUtils.getRelativeDateTimeString(context, updates.lastCheck, DateUtils.MINUTE_IN_MILLIS, DateUtils.WEEK_IN_MILLIS, 0),
                style = MaterialTheme.typography.bodyMedium, color = palette.inkMuted
            )
        }
        val progress = updates.progress
        when {
            progress != null -> {
                LinearProgressIndicator({ progress }, Modifier.fillMaxWidth().height(8.dp).semantics { contentDescription = "Scaricamento dell'aggiornamento" }, color = palette.primary, trackColor = palette.track)
                SecondaryButton("Annulla", actions.cancel)
            }
            updates.file != null -> PrimaryButton("Installa ${updates.available?.version.orEmpty()}", actions.install)
            updates.available != null -> PrimaryButton("Scarica e installa ${updates.available.version}", actions.download, icon = Lucide.Download)
            else -> SecondaryButton("Controlla aggiornamenti", { if (!updates.checking) actions.check() })
        }
    }
    Separator(Space.m)
    Toggle("Controlla all'apertura", "Ti avviso se esce una versione nuova. Decidi tu se installarla.", automatic, onAutomatic)
}

/**
 * Apre il file verificato con l'installatore di Android, appena è pronto o quando si preme «Installa».
 * La prima volta Android vuole che si consenta a PulsantPC di installare app.
 */
@Composable
fun rememberInstaller(file: File?): () -> Unit {
    val context = LocalContext.current
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        if (file != null && context.packageManager.canRequestPackageInstalls()) context.install(file)
    }
    val start = {
        if (file != null) {
            if (context.packageManager.canRequestPackageInstalls()) context.install(file)
            else {
                Toast.makeText(context, "Consenti a PulsantPC di installare l'aggiornamento, poi torna indietro.", Toast.LENGTH_LONG).show()
                permission.launch(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, "package:${context.packageName}".toUri()))
            }
        }
    }
    var opened by rememberSaveable { mutableStateOf<String?>(null) }
    LaunchedEffect(file) {
        if (file != null && opened != file.name) {
            opened = file.name
            start()
        }
    }
    return start
}

private fun Context.install(file: File) = try {
    startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(FileProvider.getUriForFile(this, "$packageName.files", file), "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
} catch (_: ActivityNotFoundException) {
    Toast.makeText(this, "Questo telefono non permette di installare app da qui.", Toast.LENGTH_LONG).show()
}
