package com.cesa028.pulsantpc.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.key
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.Link
import com.cesa028.pulsantpc.MediaAction
import com.cesa028.pulsantpc.UiState
import com.cesa028.pulsantpc.VolumeItem

class MixerActions(
    val volume: (String, Float) -> Unit, val mute: (String, Boolean) -> Unit, val touch: () -> Unit,
    val retry: () -> Unit, val disconnect: () -> Unit, val choosePc: () -> Unit, val media: (String, MediaAction) -> Unit,
    val sound: (String) -> Unit, val stopSounds: () -> Unit
)

@Composable
fun MixerScreen(state: UiState, actions: MixerActions) {
    val pc = state.pc
    val volumes = state.volumes
    if (pc == null) return Message(Lucide.Monitor, "Nessun PC collegato", "Scegli il PC da controllare: i volumi appariranno qui.") {
        PrimaryButton("Scegli il PC", actions.choosePc)
    }
    if (volumes == null && state.link == Link.UNREACHABLE) return PcNotFound(pc.name, actions)

    val online = state.link == Link.ONLINE
    val main: @Composable ColumnScope.() -> Unit = {
        Header(pc.name, state.link, actions)
        AnimatedVisibility(!online && volumes != null) { LinkBanner(state.link, actions.retry) }
        when {
            volumes == null -> Skeleton(208.dp, Modifier.semantics { contentDescription = "Carico i volumi" })
            volumes.master == null -> Panel { Text("Il PC non ha un'uscita audio attiva. Collega cuffie o casse al computer.", Modifier.padding(Space.m), style = MaterialTheme.typography.bodyLarge) }
            else -> MasterPanel(volumes.master, online, actions)
        }
    }
    val apps: @Composable ColumnScope.() -> Unit = {
        if (volumes == null) Skeleton(208.dp)
        else if (volumes.master != null) {
            if (volumes.apps.isEmpty()) Panel {
                Text("Nessun programma con audio aperto. Apri Spotify, il browser o un gioco sul PC: apparirà qui.", Modifier.padding(Space.m), style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted)
            } else Panel(Modifier.alpha(if (online) 1f else 0.5f)) {
                volumes.apps.forEachIndexed { index, app ->
                    key(app.id) {
                        if (index > 0) Separator()
                        AppRow(app, state.icons[app.id], online, actions)
                    }
                }
            }
        }
    }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        // In orizzontale volume generale e programmi stanno affiancati, senza titolo: l'altezza è poca.
        if (maxWidth >= Sizes.twoPanes) Row(Modifier.fillMaxSize().padding(horizontal = Space.m), Arrangement.spacedBy(Space.m)) {
            Pane(Modifier.weight(1f), main)
            Pane(Modifier.weight(1f), apps)
        } else Page {
            PageTitle("Volume")
            main()
            if (volumes?.master != null) SectionTitle("Programmi")
            apps()
        }
    }
}

@Composable
internal fun PcNotFound(name: String, actions: MixerActions) = Message(
    Lucide.NoWifi, "Non trovo $name",
    "Controlla che il PC sia acceso, che PulsantPC sia aperto e che il telefono usi lo stesso Wi-Fi. Intanto continuo a provare."
) {
    PrimaryButton("Riprova adesso", actions.retry)
    SecondaryButton("Scegli un altro PC", actions.choosePc)
}

@Composable
internal fun Pane(modifier: Modifier, content: @Composable ColumnScope.() -> Unit) = Column(
    modifier.fillMaxHeight().verticalScroll(rememberScrollState()).padding(vertical = Space.m).padding(bottom = LocalBarInset.current), Arrangement.spacedBy(Space.m), content = content
)

@Composable
private fun Header(name: String, link: Link, actions: MixerActions) = Panel {
    val text: @Composable (Modifier) -> Unit = { modifier ->
        Column(modifier.semantics { liveRegion = LiveRegionMode.Polite }) {
            Text(name, style = MaterialTheme.typography.titleMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            Status(if (link == Link.ONLINE) "Collegato" else "Non collegato", link == Link.ONLINE)
        }
    }
    if (largeText) Column(Modifier.padding(Space.m), Arrangement.spacedBy(Space.sm)) {
        text(Modifier)
        SecondaryButton("Scollega", actions.disconnect, icon = Lucide.Unlink, compact = true)
    } else Row(Modifier.padding(start = Space.m, top = Space.sm, end = Space.sm, bottom = Space.sm), verticalAlignment = Alignment.CenterVertically) {
        text(Modifier.weight(1f).padding(end = Space.s))
        SecondaryButton("Scollega", actions.disconnect, Modifier, Lucide.Unlink, compact = true)
    }
}

@Composable
internal fun MasterPanel(item: VolumeItem, enabled: Boolean, actions: MixerActions) = Panel(Modifier.alpha(if (enabled) 1f else 0.5f)) {
    Column(Modifier.padding(Space.m)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Generale", style = MaterialTheme.typography.titleMedium, color = palette.inkMuted)
                Text(item.level, style = MaterialTheme.typography.displayMedium, color = if (item.muted) palette.inkMuted else palette.ink, maxLines = 1)
            }
            MuteButton(item, enabled, actions.mute, actions.touch, 56.dp)
        }
        Spacer(Modifier.height(Space.sm))
        LevelBar(item, enabled, actions.volume, actions.touch, Modifier.fillMaxWidth().height(Sizes.levelLarge), item.name) {
            Icon(Lucide.Speaker, null, Modifier.align(Alignment.CenterStart).padding(start = Space.m).size(Sizes.icon), tint = palette.onPrimary)
        }
    }
}

@Composable
private fun AppRow(item: VolumeItem, icon: ImageBitmap?, enabled: Boolean, actions: MixerActions) = Column(Modifier.padding(Space.m), Arrangement.spacedBy(Space.sm)) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        if (icon == null) Tile(Lucide.App)
        else Box(Modifier.size(Sizes.tile).background(palette.raised, SmallShape), Alignment.Center) { Image(icon, null, Modifier.size(Sizes.icon)) }
        Text(item.name, Modifier.weight(1f).padding(horizontal = Space.m), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.titleMedium)
        Text(item.level, style = MaterialTheme.typography.bodyLarge.copy(fontFeatureSettings = "tnum"), color = palette.inkMuted)
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        LevelBar(item, enabled, actions.volume, actions.touch, Modifier.weight(1f).height(Sizes.level))
        Spacer(Modifier.width(Space.sm))
        MuteButton(item, enabled, actions.mute, actions.touch)
    }
}

@Composable
internal fun LinkBanner(link: Link, onRetry: () -> Unit) = Panel {
    Row(Modifier.padding(Space.m), verticalAlignment = Alignment.CenterVertically) {
        CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
        Text(
            if (link == Link.CONNECTING) "Mi ricollego al PC. I comandi tornano tra poco." else "Non trovo il PC. Controlla che sia acceso e con PulsantPC aperto.",
            Modifier.weight(1f).padding(start = Space.m), style = MaterialTheme.typography.bodyMedium
        )
        if (link == Link.UNREACHABLE) LinkButton("Riprova", onRetry)
    }
}
