package com.cesa028.pulsantpc.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.ripple
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.Link
import com.cesa028.pulsantpc.Sound
import com.cesa028.pulsantpc.SoundPage
import com.cesa028.pulsantpc.UiState
import com.cesa028.pulsantpc.asVolume

/** I suoni del PC come tasti. Si aggiungono e si ordinano dal PC. */
@Composable
fun SoundsScreen(state: UiState, actions: MixerActions) {
    val pc = state.pc
    val sounds = state.sounds
    val pages = sounds.pages
    if (pc == null) return Message(Lucide.Monitor, "Nessun PC collegato", "Scegli il PC da controllare: i suoi suoni appariranno qui.") {
        PrimaryButton("Scegli il PC", actions.choosePc)
    }
    if (pages == null && state.link == Link.UNREACHABLE) return PcNotFound(pc.name, actions)
    if (!sounds.supported) return Message(Lucide.Sounds, "Aggiorna PulsantPC sul computer", "La versione su ${pc.name} non conosce ancora i suoni. Il resto funziona comunque.") {}
    if (pages != null && pages.all { it.sounds.isEmpty() }) return Message(Lucide.Sounds, "Nessun suono", "Su ${pc.name} apri PulsantPC, vai in Suoni e trascina dentro i file audio: qui diventano tasti.") {}

    var chosen by rememberSaveable { mutableStateOf<String?>(null) }
    val page = pages?.let { all -> all.find { it.id == chosen } ?: all.first() }
    val online = state.link == Link.ONLINE
    val stopSpace = Sizes.button + Space.m

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val wide = maxWidth >= Sizes.twoPanes
        val columns = when {
            largeText -> if (wide) 2 else 1
            else -> (minOf(maxWidth, if (wide) maxWidth else Sizes.content) / 130.dp).toInt().coerceAtLeast(2)
        }
        Column(
            Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Space.m).padding(bottom = LocalBarInset.current + stopSpace),
            horizontalAlignment = Alignment.CenterHorizontally
        ) {
            Column(if (wide) Modifier else Modifier.widthIn(max = Sizes.content), Arrangement.spacedBy(Space.m)) {
                if (!wide) PageTitle("Suoni")
                AnimatedVisibility(!online && pages != null) { LinkBanner(state.link, actions.retry) }
                AnimatedVisibility(sounds.noOutput && online) {
                    Panel { Text("Il PC non ha un'uscita audio attiva. Collega cuffie o casse al computer.", Modifier.padding(Space.m), style = MaterialTheme.typography.bodyLarge) }
                }
                if (page == null) Skeleton(360.dp, Modifier.semantics { contentDescription = "Carico i suoni" })
                else {
                    val volume = sounds.asVolume()
                    LevelBar(volume, online, actions.volume, actions.touch, Modifier.fillMaxWidth().height(Sizes.level).alpha(if (online) 1f else 0.5f), "Volume dei suoni") {
                        Icon(Lucide.Speaker, null, Modifier.align(Alignment.CenterStart).padding(start = Space.sm).size(20.dp), palette.onPrimary)
                    }
                    if (pages.size > 1) PageChoice(pages, page) { chosen = it }
                    if (page.sounds.isEmpty()) Text("Questa pagina è vuota. Puoi aggiungere suoni dal PC.", Modifier.padding(Space.xs), style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted)
                    // Pochi tasti per pagina e altezze uguali per riga: basta una griglia semplice.
                    for (row in page.sounds.chunked(columns)) Row(Modifier.height(IntrinsicSize.Min), Arrangement.spacedBy(Space.sm)) {
                        for (sound in row) key(sound.id) { Pad(sound, sound.id in sounds.playing, online, actions, Modifier.weight(1f).fillMaxHeight()) }
                        repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
        }
        // Sempre nello stesso punto: quando serve, serve subito.
        val active = online && sounds.playing.isNotEmpty()
        if (page != null) SecondaryButton(
            "Ferma tutto", { if (active) { actions.touch(); actions.stopSounds() } },
            Modifier.align(Alignment.BottomCenter).padding(horizontal = Space.m).padding(bottom = LocalBarInset.current + Space.s).widthIn(max = Sizes.content).fillMaxWidth(),
            Lucide.Stop, enabled = active
        )
    }
}

@Composable
private fun PageChoice(pages: List<SoundPage>, current: SoundPage, onChoose: (String) -> Unit) =
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).selectableGroup(), Arrangement.spacedBy(Space.s)) {
        for (page in pages) {
            val on = page.id == current.id
            Box(
                Modifier.clip(PillShape).glass(PillShape, if (on) palette.primary else palette.raised, if (on) palette.primary else palette.raised, rim = false, glow = 0f)
                    .selectable(on, role = Role.Tab) { onChoose(page.id) }.heightIn(min = Sizes.touch).padding(horizontal = Space.m, vertical = Space.s),
                Alignment.Center
            ) { Text(page.name, style = MaterialTheme.typography.titleMedium, color = if (on) palette.onPrimary else palette.ink, maxLines = 1) }
        }
    }

@Composable
private fun Pad(sound: Sound, playing: Boolean, enabled: Boolean, actions: MixerActions, modifier: Modifier) {
    val touches = remember { MutableInteractionSource() }
    val pressed by touches.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed) 0.96f else 1f, tween(Motion.short), label = "pressione")
    val fill by animateColorAsState(if (playing) palette.primary else palette.glassTint, tween(Motion.short), label = "tasto")
    val ink = if (playing) palette.onPrimary else palette.ink
    Column(
        modifier.graphicsLayer { scaleX = scale; scaleY = scale }.alpha(if (enabled) 1f else 0.5f).heightIn(min = 96.dp)
            .glass(CardShape, fill, if (playing) palette.primary else palette.surface, glow = if (playing) 0.25f else 1f)
            .clickable(touches, ripple(), enabled, if (playing) "Ferma" else "Riproduci", Role.Button) { actions.touch(); actions.sound(sound.id) }
            .semantics { if (playing) stateDescription = "In riproduzione" }
            .padding(Space.sm),
        Arrangement.spacedBy(Space.s, Alignment.CenterVertically), Alignment.CenterHorizontally
    ) {
        Icon(if (playing) Lucide.Stop else Lucide.Play, null, Modifier.size(20.dp), if (playing) ink else palette.primaryText)
        Text(sound.name, style = MaterialTheme.typography.titleMedium, color = ink, textAlign = TextAlign.Center, maxLines = 3, overflow = TextOverflow.Ellipsis)
    }
}
