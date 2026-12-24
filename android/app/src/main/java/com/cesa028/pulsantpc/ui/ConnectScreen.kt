package com.cesa028.pulsantpc.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.TextAutoSize
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.Link
import com.cesa028.pulsantpc.Pairing
import com.cesa028.pulsantpc.SavedPc
import com.cesa028.pulsantpc.UiState
import com.cesa028.pulsantpc.net.FoundPc
import com.cesa028.pulsantpc.net.PcAddress

/** Primo avvio: tre passi e un'azione principale. In orizzontale su due colonne, così il pulsante si vede subito. */
@Composable
fun WelcomeScreen(found: List<FoundPc>, onScan: () -> Unit, onPair: (PcAddress, String) -> Unit, onSettings: () -> Unit) = BoxWithConstraints(Modifier.fillMaxSize(), Alignment.Center) {
    var searching by rememberSaveable { mutableStateOf(false) }
    val intro: @Composable ColumnScope.() -> Unit = {
        Hero(Lucide.Devices)
        Text("Controlla il PC dal telefono", Modifier.semantics { heading() }, style = MaterialTheme.typography.headlineLarge, textAlign = TextAlign.Center)
    }
    val steps: @Composable ColumnScope.() -> Unit = {
        Panel {
            Column(Modifier.padding(Space.m), Arrangement.spacedBy(Space.m)) {
                Step(1, "Apri PulsantPC sul computer")
                Step(2, "Premi «Collega un telefono»")
                Step(3, "Inquadra il codice che appare")
            }
        }
        PrimaryButton("Inquadra il QR", onScan, icon = Lucide.Scan)
        if (searching) Nearby("PC trovati in rete", found, onPair) else LinkButton("Cerca il PC in rete", { searching = true })
    }
    if (maxWidth >= Sizes.twoPanes && maxWidth > maxHeight) Row(Modifier.widthIn(max = Sizes.content * 2).padding(horizontal = Space.l), Arrangement.spacedBy(Space.l), Alignment.CenterVertically) {
        WelcomeColumn(Modifier.weight(1f), intro)
        WelcomeColumn(Modifier.weight(1f).padding(end = Space.xl), steps)
    } else WelcomeColumn(Modifier.widthIn(max = Sizes.content).padding(horizontal = Space.l)) {
        Spacer(Modifier.height(Space.l)) // il pulsante delle impostazioni sta in alto
        intro()
        steps()
    }
    IconButton(onSettings, Modifier.align(Alignment.TopEnd).padding(Space.s).size(Sizes.touch)) { Icon(Lucide.Settings, "Impostazioni", tint = palette.ink) }
}

@Composable
private fun WelcomeColumn(modifier: Modifier, content: @Composable ColumnScope.() -> Unit) =
    Column(modifier.verticalScroll(rememberScrollState()).padding(vertical = Space.m), Arrangement.spacedBy(Space.m), Alignment.CenterHorizontally, content)

/** PC già abbinati: si passa da uno all'altro con un tocco. */
@Composable
fun PcsScreen(
    state: UiState, onChoose: (SavedPc) -> Unit, onDisconnect: () -> Unit, onForget: (SavedPc) -> Unit,
    onScan: () -> Unit, onPair: (PcAddress, String) -> Unit
) = Page {
    PageTitle("I tuoi PC")
    Panel {
        state.pcs.sortedByDescending { it.hostId == state.pc?.hostId }.forEachIndexed { index, pc ->
            if (index > 0) Separator()
            if (pc.hostId == state.pc?.hostId) CurrentRow(pc, state.link, onDisconnect)
            else SavedRow(pc, state.found.any { it.hostId == pc.hostId }, { onChoose(pc) }, { onForget(pc) })
        }
    }
    SecondaryButton("Aggiungi un PC", onScan, icon = Lucide.Scan)
    Nearby("Altri PC in rete", state.found.filter { pc -> state.pcs.none { it.hostId == pc.hostId } }, onPair)
}

/** PC in rete ancora da abbinare, e in fondo l'indirizzo scritto a mano. */
@Composable
private fun Nearby(title: String, found: List<FoundPc>, onPair: (PcAddress, String) -> Unit) {
    var typing by rememberSaveable { mutableStateOf(false) }
    Column(Modifier.fillMaxWidth(), Arrangement.spacedBy(Space.sm)) {
        SectionTitle(title)
        Panel {
            if (found.isEmpty()) Row(Modifier.heightIn(min = 72.dp).padding(Space.m), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(Sizes.tile), Alignment.Center) { CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp) }
                Text("Sto cercando. Il telefono deve usare lo stesso Wi-Fi del PC.", Modifier.padding(start = Space.m), style = MaterialTheme.typography.bodyMedium, color = palette.inkMuted)
            }
            found.forEachIndexed { index, pc ->
                if (index > 0) Separator()
                PcRow(pc.name, Lucide.Monitor, Modifier.clickable(onClickLabel = "Collega") { onPair(pc.address, pc.name) }, status = { Status("Da collegare", false) }) {
                    Icon(Lucide.Next, null, Modifier.size(Sizes.icon), palette.inkMuted)
                }
            }
        }
        LinkButton("Scrivi l'indirizzo del PC", { typing = true }, Modifier.align(Alignment.CenterHorizontally))
    }
    if (typing) AddressDialog({ typing = false }) {
        typing = false
        onPair(it, "PC")
    }
}

@Composable
private fun Step(number: Int, text: String) = Row(verticalAlignment = Alignment.CenterVertically) {
    Box(Modifier.size(Space.xl).background(palette.primarySoft, CircleShape), Alignment.Center) {
        Text("$number", style = MaterialTheme.typography.titleMedium, color = palette.primaryText)
    }
    Text(text, Modifier.padding(start = Space.m), style = MaterialTheme.typography.bodyLarge)
}

@Composable
private fun PcRow(name: String, icon: ImageVector, modifier: Modifier = Modifier, active: Boolean = false, status: @Composable () -> Unit, end: @Composable () -> Unit) =
    Row(modifier.fillMaxWidth().heightIn(min = 72.dp).padding(start = Space.m, top = Space.sm, end = Space.sm, bottom = Space.sm), verticalAlignment = Alignment.CenterVertically) {
        Tile(icon, active)
        Column(Modifier.weight(1f).padding(horizontal = Space.m)) {
            Text(name, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            status()
        }
        end()
    }

@Composable
private fun CurrentRow(pc: SavedPc, link: Link, onDisconnect: () -> Unit) {
    val online = link == Link.ONLINE
    PcRow(pc.name, Lucide.Monitor, active = true, status = { Status(if (online) "Collegato" else "Mi ricollego", online) }) {
        if (!largeText) SecondaryButton("Scollega", onDisconnect, Modifier, compact = true)
    }
    if (largeText) SecondaryButton("Scollega", onDisconnect, Modifier.fillMaxWidth().padding(start = Space.m, end = Space.m, bottom = Space.m), compact = true)
}

@Composable
private fun SavedRow(pc: SavedPc, visible: Boolean, onChoose: () -> Unit, onForget: () -> Unit) {
    var open by remember { mutableStateOf(false) }
    PcRow(pc.name, Lucide.Monitor, Modifier.clickable(onClickLabel = "Collega", onClick = onChoose), status = { Status(if (visible) "In rete, tocca per passare" else "Tocca per collegarti", false) }) {
        Box {
            IconButton({ open = true }, Modifier.size(Sizes.touch)) { Icon(Lucide.More, "Altro per ${pc.name}", Modifier.size(Sizes.icon), palette.ink) }
            DropdownMenu(open, { open = false }, shape = SmallShape, containerColor = palette.surface) {
                DropdownMenuItem(
                    { Text("Dimentica", style = MaterialTheme.typography.bodyLarge, color = palette.danger) }, { open = false; onForget() },
                    leadingIcon = { Icon(Lucide.Trash, null, Modifier.size(20.dp), palette.danger) }
                )
            }
        }
    }
}

@Composable
private fun AddressDialog(onClose: () -> Unit, onConfirm: (PcAddress) -> Unit) {
    var text by rememberSaveable { mutableStateOf("") }
    var failed by rememberSaveable { mutableStateOf(false) }
    fun confirm() {
        val address = PcAddress.parse(text)
        if (address == null) failed = true else onConfirm(address)
    }
    AlertDialog(
        onDismissRequest = onClose,
        title = { Text("Indirizzo del PC") },
        text = {
            OutlinedTextField(
                text, { text = it; failed = false }, singleLine = true, isError = failed,
                label = { Text("Per esempio 192.168.1.20") },
                supportingText = { if (failed) Text("Serve un indirizzo della rete di casa, per esempio 192.168.1.20.") },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go),
                keyboardActions = KeyboardActions(onGo = { confirm() })
            )
        },
        confirmButton = { TextButton(::confirm, enabled = text.isNotBlank()) { Text("Collega") } },
        dismissButton = { TextButton(onClose) { Text("Annulla") } }
    )
}

@Composable
fun PairingScreen(pairing: Pairing, onConfirm: () -> Unit, onCancel: () -> Unit) = Box(Modifier.fillMaxSize(), Alignment.Center) {
    val compare = pairing as? Pairing.Compare
    val waiting = compare == null || compare.confirmed
    Column(Modifier.widthIn(max = Sizes.content).verticalScroll(rememberScrollState()).padding(Space.l), Arrangement.spacedBy(Space.m), Alignment.CenterHorizontally) {
        Hero(Lucide.Devices)
        Text(
            when {
                compare == null -> "Mi collego a ${(pairing as Pairing.Working).name}"
                compare.confirmed -> "Ora conferma sul PC"
                else -> "È lo stesso codice?"
            }, Modifier.semantics { heading() }, style = MaterialTheme.typography.headlineSmall, textAlign = TextAlign.Center
        )
        if (!waiting) Text("Confrontalo con quello su ${compare.name}.", style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted, textAlign = TextAlign.Center)
        if (compare != null) Panel {
            Text(
                "${compare.code.take(3)} ${compare.code.drop(3)}",
                Modifier.fillMaxWidth().padding(vertical = Space.l).semantics { contentDescription = compare.code.toList().joinToString(" ") },
                style = MaterialTheme.typography.displayMedium, color = palette.primaryText, textAlign = TextAlign.Center, maxLines = 1,
                autoSize = TextAutoSize.StepBased(maxFontSize = MaterialTheme.typography.displayMedium.fontSize)
            )
        }
        if (waiting) CircularProgressIndicator(Modifier.padding(Space.s)) else PrimaryButton("Sì, è uguale", onConfirm)
        SecondaryButton(if (waiting) "Annulla" else "No, annulla", onCancel)
    }
}
