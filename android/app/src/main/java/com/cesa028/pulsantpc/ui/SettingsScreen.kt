package com.cesa028.pulsantpc.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.BuildConfig
import com.cesa028.pulsantpc.Preferences
import com.cesa028.pulsantpc.ThemeChoice
import com.cesa028.pulsantpc.Updates
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** @param onBack null quando la pagina si apre dalla barra in basso */
@Composable
fun SettingsScreen(
    preferences: Preferences, glassAvailable: Boolean, onChange: (Preferences) -> Unit,
    updates: Updates, update: UpdateActions, onAbout: () -> Unit, onBack: (() -> Unit)?
) = Page {
    if (onBack != null) BackButton(onBack)
    PageTitle("Impostazioni")
    SectionTitle("Uso")
    Panel {
        Toggle("Vibrazione al tocco", "Un colpetto quando tocchi un comando.", preferences.vibrate) { onChange(preferences.copy(vibrate = it)) }
        Separator(Space.m)
        Toggle("Schermo sempre acceso", "Solo mentre l'app è aperta. Consuma più batteria.", preferences.keepScreenOn) { onChange(preferences.copy(keepScreenOn = it)) }
    }
    SectionTitle("Aspetto")
    Row(Modifier.fillMaxWidth().glass(PillShape, palette.raised, palette.raised, rim = false).padding(Space.xs).selectableGroup()) {
        for (choice in ThemeChoice.entries) {
            val on = preferences.theme == choice
            Box(
                Modifier.weight(1f).heightIn(min = Sizes.touch).clip(PillShape).background(if (on) palette.primary else Color.Transparent)
                    .selectable(on, role = Role.RadioButton) { onChange(preferences.copy(theme = choice)) }, Alignment.Center
            ) { Text(choice.label, style = MaterialTheme.typography.bodyMedium, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal, color = if (on) palette.onPrimary else palette.ink, maxLines = 1) }
        }
    }
    if (glassAvailable) Panel {
        Toggle("Effetto vetro", "Se l'app va a scatti, spegnilo.", preferences.glass) { onChange(preferences.copy(glass = it)) }
    }
    SectionTitle("Aggiornamenti")
    UpdatePanel(updates, update, preferences.checkUpdates) { onChange(preferences.copy(checkUpdates = it)) }
    SectionTitle("App")
    Panel { Link("Informazioni", "Versione ${BuildConfig.VERSION_NAME}, licenze e registro", onAbout) }
}

@Composable
fun AboutScreen(onLicense: (String) -> Unit, onCopyLog: () -> Unit, onBack: () -> Unit) = Page {
    BackButton(onBack)
    PageTitle("Informazioni")
    Panel {
        Column(Modifier.padding(Space.m)) {
            Text("PulsantPC", style = MaterialTheme.typography.titleLarge)
            Text("Versione ${BuildConfig.VERSION_NAME}\n© 2026 Cesa028. Licenza MIT.", style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted)
        }
    }
    Panel {
        for ((title, detail, file) in documents) {
            Link(title, detail) { onLicense(file) }
            Separator(Space.m)
        }
        Link("Copia il registro degli errori", "Utile per chiedere aiuto. Resta sul telefono finché non lo incolli.", onCopyLog)
    }
}

private val documents = listOf(
    Triple("Licenza di PulsantPC", "MIT", "LICENSE.txt"),
    Triple("Componenti di terze parti", "Nomi e licenze", "THIRD-PARTY-NOTICES.md"),
    Triple("Licenza Apache 2.0", "Testo completo", "Apache-2.0.txt"),
    Triple("Licenza delle icone Lucide", "ISC", "Lucide-ISC.txt")
)

@Composable
fun LicenseScreen(file: String, onBack: () -> Unit) {
    val assets = LocalContext.current.assets
    val text by produceState("", file) {
        value = withContext(Dispatchers.IO) { assets.open(file).bufferedReader().use { it.readText() } }
    }
    Page {
        BackButton(onBack)
        PageTitle(documents.find { it.third == file }?.first.orEmpty())
        SelectionContainer { Text(text, style = MaterialTheme.typography.bodyMedium) }
    }
}

@Composable
private fun BackButton(onBack: () -> Unit) = Row(
    Modifier.heightIn(min = Sizes.touch).glass(PillShape).clickable(role = Role.Button, onClick = onBack).padding(start = Space.s, end = Space.m),
    verticalAlignment = Alignment.CenterVertically
) {
    Icon(Lucide.Back, null, Modifier.size(Sizes.icon), palette.primaryText)
    Text("Indietro", style = MaterialTheme.typography.titleMedium, color = palette.primaryText)
}

@Composable
private fun Labels(title: String, detail: String, modifier: Modifier) = Column(modifier.padding(vertical = Space.sm).padding(end = Space.m)) {
    Text(title, style = MaterialTheme.typography.titleMedium)
    Text(detail, style = MaterialTheme.typography.bodyMedium, color = palette.inkMuted)
}

@Composable
private fun Link(title: String, detail: String, onClick: () -> Unit) =
    Row(Modifier.fillMaxWidth().clickable(role = Role.Button, onClick = onClick).heightIn(min = 72.dp).padding(horizontal = Space.m), verticalAlignment = Alignment.CenterVertically) {
        Labels(title, detail, Modifier.weight(1f))
        Icon(Lucide.Next, null, Modifier.size(Sizes.icon), palette.inkMuted)
    }

@Composable
internal fun Toggle(title: String, detail: String, value: Boolean, onChange: (Boolean) -> Unit) =
    Row(Modifier.fillMaxWidth().toggleable(value, role = Role.Switch, onValueChange = onChange).heightIn(min = 72.dp).padding(horizontal = Space.m), verticalAlignment = Alignment.CenterVertically) {
        Labels(title, detail, Modifier.weight(1f))
        // Il contenuto vuoto tiene il pallino grande anche da spento.
        Switch(value, null, thumbContent = {}, colors = SwitchDefaults.colors(
            checkedThumbColor = Color.White, checkedTrackColor = palette.primary, checkedBorderColor = palette.primary,
            uncheckedThumbColor = Color.White, uncheckedTrackColor = palette.control, uncheckedBorderColor = palette.control
        ))
    }
