package com.cesa028.pulsantpc.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.VolumeItem
import kotlin.math.roundToInt

val VolumeItem.percent get() = "${(volume * 100).roundToInt()}%"
val VolumeItem.level get() = if (muted) "Muto" else percent

/** Con i caratteri di Android molto grandi alcune righe diventano colonne. */
val largeText @Composable get() = LocalDensity.current.fontScale > 1.3f

@Composable
private fun PillButton(text: String, onClick: () -> Unit, modifier: Modifier, icon: ImageVector?, fill: Color, ink: Color, compact: Boolean = false, enabled: Boolean = true) {
    val touches = remember { MutableInteractionSource() }
    val pressed by touches.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed) 0.97f else 1f, tween(Motion.short), label = "pressione")
    Row(
        modifier.graphicsLayer { scaleX = scale; scaleY = scale }.heightIn(min = if (compact) Sizes.touch else Sizes.button)
            .glass(PillShape, fill, fill, rim = LocalGlass.current, glow = 0.25f)
            .clickable(touches, ripple(), enabled, role = Role.Button, onClick = onClick)
            .padding(horizontal = if (compact) Space.m else Space.l, vertical = Space.s),
        Arrangement.Center, Alignment.CenterVertically
    ) {
        if (icon != null) Icon(icon, null, Modifier.padding(end = Space.s).size(20.dp), ink)
        Text(text, style = MaterialTheme.typography.titleMedium, color = ink, textAlign = TextAlign.Center)
    }
}

@Composable
fun PrimaryButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier.fillMaxWidth(), icon: ImageVector? = null) =
    PillButton(text, onClick, modifier, icon, palette.primary, palette.onPrimary)

@Composable
fun SecondaryButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier.fillMaxWidth(), icon: ImageVector? = null, compact: Boolean = false, enabled: Boolean = true) =
    PillButton(text, onClick, modifier, icon, palette.raised, if (enabled) palette.ink else palette.inkMuted, compact, enabled)

@Composable
fun LinkButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier) = TextButton(onClick, modifier.heightIn(min = Sizes.touch)) {
    Text(text, style = MaterialTheme.typography.titleMedium, color = palette.primaryText, textAlign = TextAlign.Center)
}

/** Scheda di vetro che raggruppa più righe. */
@Composable
fun Panel(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) = Column(modifier.fillMaxWidth().glass(CardShape), content = content)

/** Riga tra le voci di un gruppo: parte dopo l'icona. */
@Composable
fun Separator(inset: Dp = 72.dp) = HorizontalDivider(Modifier.padding(start = inset), color = palette.line)

@Composable
fun Tile(icon: ImageVector, active: Boolean = false) = Box(Modifier.size(Sizes.tile).background(if (active) palette.primarySoft else palette.raised, SmallShape), Alignment.Center) {
    Icon(icon, null, Modifier.size(Sizes.icon), if (active) palette.primaryText else palette.ink)
}

@Composable
fun Hero(icon: ImageVector) = Box(Modifier.size(88.dp).background(palette.primarySoft, RoundedCornerShape(Radius.large)), Alignment.Center) {
    Icon(icon, null, Modifier.size(40.dp), palette.primaryText)
}

@Composable
fun SectionTitle(text: String) = Text(text, Modifier.padding(start = Space.xs, top = Space.s).semantics { heading() }, style = MaterialTheme.typography.titleLarge)

@Composable
fun PageTitle(text: String) = Text(text, Modifier.padding(start = Space.xs).semantics { heading() }, style = MaterialTheme.typography.headlineLarge)

/** Pagina che scorre, centrata sugli schermi larghi e con lo spazio per la barra in basso. */
@Composable
fun Page(content: @Composable ColumnScope.() -> Unit) = Column(
    Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Space.m).padding(bottom = LocalBarInset.current), horizontalAlignment = Alignment.CenterHorizontally
) { Column(Modifier.widthIn(max = Sizes.content), Arrangement.spacedBy(Space.m), content = content) }

/** Messaggio al centro della pagina, con al massimo un'azione principale. */
@Composable
fun Message(icon: ImageVector, title: String, text: String, actions: @Composable ColumnScope.() -> Unit) = Box(
    Modifier.fillMaxSize().padding(bottom = LocalBarInset.current), Alignment.Center
) {
    Column(Modifier.widthIn(max = Sizes.content).verticalScroll(rememberScrollState()).padding(Space.l), Arrangement.spacedBy(Space.m), Alignment.CenterHorizontally) {
        Hero(icon)
        Text(title, Modifier.semantics { heading() }, style = MaterialTheme.typography.headlineSmall, textAlign = TextAlign.Center)
        Text(text, style = MaterialTheme.typography.bodyLarge, color = palette.inkMuted, textAlign = TextAlign.Center)
        actions()
    }
}

/** Pallino e scritta: lo stato non è affidato solo al colore. */
@Composable
fun Status(text: String, online: Boolean) = Row(verticalAlignment = Alignment.CenterVertically) {
    val color = if (online) palette.success else palette.inkMuted
    if (online) Box(Modifier.padding(end = Space.s).size(Space.s).background(color, CircleShape))
    Text(text, style = MaterialTheme.typography.bodyMedium, color = color)
}

/** Sagoma mostrata finché non arrivano i dati. */
@Composable
fun Skeleton(height: Dp, modifier: Modifier = Modifier) {
    val pulse by rememberInfiniteTransition(label = "attesa").animateFloat(0.4f, 0.9f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "attesa")
    Box(modifier.fillMaxWidth().height(height).alpha(pulse).background(palette.raised, CardShape))
}

/**
 * Barra larga da trascinare. Il volume segue lo spostamento del dito e non il punto toccato:
 * sfiorarla per sbaglio non può far saltare l'audio al massimo.
 */
@Composable
fun LevelBar(item: VolumeItem, enabled: Boolean, onVolume: (String, Float) -> Unit, onTouch: () -> Unit, modifier: Modifier = Modifier, label: String = "Volume di ${item.name}", content: @Composable BoxScope.() -> Unit = {}) {
    val current by rememberUpdatedState(item)
    var area by remember { mutableStateOf(IntSize(2, 1)) }
    var level by remember { mutableFloatStateOf(0f) }
    var dragging by remember { mutableStateOf(false) }
    val interactions = remember { MutableInteractionSource() }
    val focused by interactions.collectIsFocusedAsState()
    val fill by animateColorAsState(if (item.muted) palette.control else palette.primary, tween(Motion.short), label = "livello")
    val mark = palette.onPrimary

    fun move(value: Float) {
        val next = value.coerceIn(0f, 1f)
        // Un colpetto quando si arriva in fondo.
        if (next != level && (next == 0f || next == 1f)) onTouch()
        level = next
        onVolume(current.id, (next * 100).roundToInt() / 100f)
    }

    Box(
        modifier.clip(PillShape).background(palette.track)
            .then(if (focused) Modifier.border(3.dp, palette.primaryText, PillShape) else Modifier)
            .onSizeChanged { area = it }
            .drawBehind {
                // A zero resta un pallino: la tacca bianca indica sempre il punto.
                val end = size.height + (size.width - size.height) * if (dragging) level else item.volume
                val thickness = 4.dp.toPx()
                drawRoundRect(fill, size = Size(end, size.height), cornerRadius = CornerRadius(size.height / 2))
                drawRoundRect(mark, Offset(end - 14.dp.toPx() - thickness, size.height * 0.28f), Size(thickness, size.height * 0.44f), CornerRadius(thickness / 2))
            }
            .draggable(
                rememberDraggableState { move(level + it / (area.width - area.height).coerceAtLeast(1)) }, Orientation.Horizontal, enabled,
                onDragStarted = { level = current.volume; dragging = true; onTouch() },
                onDragStopped = { dragging = false }
            )
            .onKeyEvent { event ->
                val step = when (event.key) {
                    Key.DirectionRight -> 0.02f
                    Key.DirectionLeft -> -0.02f
                    else -> return@onKeyEvent false
                }
                if (enabled && event.type == KeyEventType.KeyDown) {
                    level = current.volume
                    move(level + step)
                }
                enabled
            }
            .focusable(enabled, interactions)
            .clearAndSetSemantics {
                contentDescription = label
                stateDescription = if (item.muted) "${item.percent}, muto" else item.percent
                progressBarRangeInfo = ProgressBarRangeInfo(item.volume, 0f..1f)
                if (enabled) setProgress { onVolume(item.id, it.coerceIn(0f, 1f)); true } else disabled()
            },
        content = content
    )
}

@Composable
fun MuteButton(item: VolumeItem, enabled: Boolean, onMute: (String, Boolean) -> Unit, onTouch: () -> Unit, size: Dp = Sizes.touch) = FilledIconToggleButton(
    item.muted, { onTouch(); onMute(item.id, it) }, Modifier.size(size), enabled, CircleShape,
    IconButtonDefaults.filledIconToggleButtonColors(
        containerColor = palette.raised, contentColor = palette.ink,
        checkedContainerColor = palette.primary, checkedContentColor = palette.onPrimary,
        disabledContainerColor = palette.raised, disabledContentColor = palette.ink
    )
) {
    Icon(if (item.muted) Lucide.Mute else Lucide.Volume, if (item.muted) "Riattiva ${item.name}" else "Silenzia ${item.name}", Modifier.size(Sizes.icon))
}
