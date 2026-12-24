package com.cesa028.pulsantpc.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.Link
import com.cesa028.pulsantpc.MediaAction
import com.cesa028.pulsantpc.Player
import com.cesa028.pulsantpc.UiState

/** Quello che il PC sta riproducendo, con i comandi. */
@Composable
fun MusicScreen(state: UiState, actions: MixerActions) {
    val pc = state.pc
    val players = state.players
    if (pc == null) return Message(Lucide.Monitor, "Nessun PC collegato", "Scegli il PC da controllare: la musica apparirà qui.") {
        PrimaryButton("Scegli il PC", actions.choosePc)
    }
    if (players == null && state.link == Link.UNREACHABLE) return PcNotFound(pc.name, actions)
    if (!state.mediaSupported) return Message(Lucide.Music, "Aggiorna PulsantPC sul computer", "La versione su ${pc.name} non conosce ancora la musica. Volume e muto funzionano comunque.") {}
    if (players != null && players.isEmpty()) return Message(Lucide.Music, "Nessuna musica", "Fai partire una canzone o un video su ${pc.name}: titolo e comandi appariranno qui.") {}

    val shown = players?.let { chosen(it) }
    val online = state.link == Link.ONLINE
    val banner: @Composable () -> Unit = { AnimatedVisibility(!online && players != null) { LinkBanner(state.link, actions.retry) } }
    val rest: @Composable ColumnScope.() -> Unit = {
        state.volumes?.master?.let { MasterPanel(it, online, actions) }
        val others = players.orEmpty().filter { it.id != shown?.first?.id }
        if (others.isNotEmpty()) {
            SectionTitle("Altri programmi")
            Panel(Modifier.alpha(if (online) 1f else 0.5f)) {
                others.forEachIndexed { index, player ->
                    key(player.id) {
                        if (index > 0) Separator()
                        OtherRow(player, state.arts[player.art], online, { shown?.second?.invoke(player.id) }, actions)
                    }
                }
            }
        }
    }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        if (maxWidth >= Sizes.twoPanes) Row(Modifier.fillMaxSize().padding(horizontal = Space.m), Arrangement.spacedBy(Space.m)) {
            Pane(Modifier.weight(1f)) {
                banner()
                if (shown == null) Loading() else PlayerPanel(shown.first, state.arts[shown.first.art], online, actions, 140.dp)
            }
            Pane(Modifier.weight(1f), rest)
        } else Page {
            PageTitle("Musica")
            banner()
            if (shown == null) Loading() else PlayerPanel(shown.first, state.arts[shown.first.art], online, actions, 280.dp)
            rest()
        }
    }
}

/**
 * Quale lettore mostrare in grande: resta quello scelto finché esiste, per non cambiare sotto il dito.
 * Se è in pausa e un altro inizia a suonare, si passa a quello.
 */
@Composable
private fun chosen(players: List<Player>): Pair<Player, (String) -> Unit> {
    var id by rememberSaveable { mutableStateOf<String?>(null) }
    val current = players.find { it.id == id } ?: players.find { it.playing } ?: players.first()
    val playing = players.filter { it.playing }.map { it.id }.toSet()
    var before by remember { mutableStateOf(playing) }
    LaunchedEffect(playing, current.id) {
        val started = (playing - before).firstOrNull()
        id = if (!current.playing && started != null) started else current.id
        before = playing
    }
    return current to { id = it }
}

@Composable
private fun Loading() = Skeleton(360.dp, Modifier.semantics { contentDescription = "Carico la musica" })

@Composable
private fun PlayerPanel(player: Player, art: ImageBitmap?, enabled: Boolean, actions: MixerActions, coverSize: Dp) = Panel(Modifier.alpha(if (enabled) 1f else 0.5f)) {
    Column(Modifier.fillMaxWidth().padding(Space.m), Arrangement.spacedBy(Space.m), Alignment.CenterHorizontally) {
        Crossfade(art, animationSpec = tween(Motion.medium), label = "copertina") { Cover(it, coverSize, Radius.card, 56.dp) }
        Column(Modifier.fillMaxWidth().semantics(mergeDescendants = true) {}, horizontalAlignment = Alignment.CenterHorizontally) {
            Text(player.title.ifEmpty { player.app }, style = MaterialTheme.typography.titleLarge, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)
            if (player.artist.isNotEmpty()) Text(player.artist, style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted, textAlign = TextAlign.Center, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(player.app, Modifier.padding(top = Space.xs), style = MaterialTheme.typography.bodyMedium, color = palette.inkMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Row(horizontalArrangement = Arrangement.spacedBy(Space.l), verticalAlignment = Alignment.CenterVertically) {
            fun run(action: MediaAction) {
                actions.touch()
                actions.media(player.id, action)
            }
            RoundButton(Lucide.SkipBack, "Brano precedente", enabled && player.canPrevious) { run(MediaAction.PREVIOUS) }
            PlayButton(player, enabled, 72.dp, main = true) { run(it) }
            RoundButton(Lucide.SkipNext, "Brano successivo", enabled && player.canNext) { run(MediaAction.NEXT) }
        }
    }
}

@Composable
private fun OtherRow(player: Player, art: ImageBitmap?, enabled: Boolean, onChoose: () -> Unit, actions: MixerActions) =
    Row(Modifier.fillMaxWidth().clickable(role = Role.Button, onClickLabel = "Mostra in grande", onClick = onChoose).padding(Space.m), verticalAlignment = Alignment.CenterVertically) {
        if (art == null) Tile(Lucide.Music) else Cover(art, Sizes.tile, Radius.small, Sizes.icon)
        Column(Modifier.weight(1f).padding(horizontal = Space.m)) {
            Text(player.title.ifEmpty { player.app }, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(if (player.artist.isEmpty()) player.app else "${player.artist}, ${player.app}", style = MaterialTheme.typography.bodyMedium, color = palette.inkMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        PlayButton(player, enabled, Sizes.touch, main = false) {
            actions.touch()
            actions.media(player.id, it)
        }
    }

@Composable
private fun PlayButton(player: Player, enabled: Boolean, size: Dp, main: Boolean, onRun: (MediaAction) -> Unit) = RoundButton(
    if (player.playing) Lucide.Pause else Lucide.Play, if (player.playing) "Pausa" else "Riproduci", enabled && player.canToggle, size, main
) { onRun(if (player.playing) MediaAction.PAUSE else MediaAction.PLAY) }

@Composable
private fun RoundButton(icon: ImageVector, label: String, enabled: Boolean, size: Dp = 56.dp, main: Boolean = false, onClick: () -> Unit) {
    val fill = if (main) palette.primary else palette.raised
    val ink = if (main) palette.onPrimary else palette.ink
    FilledIconButton(
        onClick, Modifier.size(size).alpha(if (enabled) 1f else 0.4f), enabled, CircleShape,
        IconButtonDefaults.filledIconButtonColors(fill, ink, fill, ink)
    ) { Icon(icon, label, Modifier.size(if (main) 32.dp else Sizes.icon)) }
}

@Composable
private fun Cover(art: ImageBitmap?, size: Dp, radius: Dp, icon: Dp) = Box(
    Modifier.sizeIn(maxWidth = size, maxHeight = size).aspectRatio(1f).clip(RoundedCornerShape(radius)).background(palette.raised), Alignment.Center
) {
    if (art == null) Icon(Lucide.Music, null, Modifier.size(icon), palette.inkMuted)
    else Image(art, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
}
