package com.cesa028.pulsantpc.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Build
import android.view.HapticFeedbackConstants
import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.layer.GraphicsLayer
import androidx.compose.ui.graphics.layer.drawLayer
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import com.cesa028.pulsantpc.MainViewModel
import com.cesa028.pulsantpc.Pairing
import com.cesa028.pulsantpc.UiState

/** Voci della barra. */
private enum class Tab(val label: String, val icon: ImageVector) {
    VOLUME("Volume", Lucide.Sliders), MUSIC("Musica", Lucide.Music), SOUNDS("Suoni", Lucide.Sounds), PCS("PC", Lucide.Monitor), SETTINGS("Opzioni", Lucide.Settings)
}

/** Schermate che coprono la barra. */
private enum class Screen { TABS, WELCOME, SCAN, PAIRING, SETTINGS, ABOUT, LICENSE }

@Composable
fun AppScreens(state: UiState, model: MainViewModel, glassAvailable: Boolean) {
    var tab by rememberSaveable { mutableStateOf(if (state.pc == null) Tab.PCS else Tab.VOLUME) }
    var opened by rememberSaveable { mutableStateOf<Screen?>(null) } // schermata aperta sopra quella principale
    var license by rememberSaveable { mutableStateOf("LICENSE.txt") }
    var lastPairing by remember { mutableStateOf<Pairing?>(null) } // serve durante la dissolvenza in uscita
    state.pairing?.let { lastPairing = it }
    val pages = rememberSaveableStateHolder()
    val context = LocalContext.current
    val install = rememberInstaller(state.updates.file)
    val view = LocalView.current

    // Collegato un PC si va ai volumi, scollegato si torna all'elenco. Ruotando lo schermo non cambia nulla.
    var lastPc by rememberSaveable { mutableStateOf(state.pc?.hostId) }
    LaunchedEffect(state.pc?.hostId) {
        if (state.pc?.hostId != lastPc) tab = if (state.pc == null) Tab.PCS else Tab.VOLUME
        lastPc = state.pc?.hostId
    }

    val base = if (state.pcs.isEmpty()) Screen.WELCOME else Screen.TABS
    val screen = if (state.pairing != null) Screen.PAIRING else opened ?: base
    val back = {
        opened = when (screen) {
            Screen.LICENSE -> Screen.ABOUT
            Screen.ABOUT -> if (base == Screen.WELCOME) Screen.SETTINGS else null
            else -> null
        }
    }
    BackHandler(screen != base) { if (screen == Screen.PAIRING) model.cancelPairing() else back() }
    // Dalle altre schede Indietro porta prima alla scheda Volume.
    BackHandler(screen == Screen.TABS && tab != Tab.VOLUME) { tab = Tab.VOLUME }

    val mixer = MixerActions(
        model::setVolume, model::setMuted,
        touch = { if (state.preferences.vibrate) view.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY) },
        retry = model::retry, disconnect = model::disconnect, choosePc = { tab = Tab.PCS }, media = model::media, sound = model::toggleSound, stopSounds = model::stopSounds
    )
    val settings: @Composable ((() -> Unit)?) -> Unit = { onBack ->
        SettingsScreen(state.preferences, glassAvailable, model::setPreferences, state.updates, UpdateActions(model::checkUpdates, model::downloadUpdate, model::cancelDownload, install), { opened = Screen.ABOUT }, onBack)
    }

    BoxWithConstraints(Modifier.fillMaxSize().background(palette.bg)) {
        val rail = maxWidth > maxHeight && maxHeight < 480.dp // telefono in orizzontale
        val density = LocalDensity.current
        val page = rememberGraphicsLayer()
        var barTop by remember { mutableStateOf(Offset.Zero) }
        var barSpace by remember { mutableStateOf(0.dp) }
        val tabs = screen == Screen.TABS
        val glass = LocalGlass.current && !rail

        // La pagina scorre sotto la barra: la si registra in un livello che la barra ridisegna sfocato.
        Box(Modifier.fillMaxSize().let { box ->
            if (!tabs || !glass) box else box.drawWithContent {
                page.record { this@drawWithContent.drawContent() }
                drawLayer(page)
            }
        }) {
            // Con le animazioni disattivate in Android il passaggio è immediato.
            AnimatedContent(screen to tab.takeIf { tabs }, transitionSpec = {
                (fadeIn(tween(Motion.medium)) + slideInVertically(tween(Motion.medium)) { it / 40 }) togetherWith fadeOut(tween(Motion.short))
            }, label = "schermata") { (shown, shownTab) ->
                val edges = WindowInsets.safeDrawing.only(if (shownTab != null) WindowInsetsSides.Top + WindowInsetsSides.Horizontal else WindowInsetsSides.Top + WindowInsetsSides.Horizontal + WindowInsetsSides.Bottom)
                val area = if (shown == Screen.SCAN) Modifier else Modifier.windowInsetsPadding(edges).padding(end = if (shownTab != null && rail) RailSpace else 0.dp)
                CompositionLocalProvider(LocalBarInset provides when {
                    shownTab == null -> 0.dp // schermata intera: il margine è già in [edges]
                    rail -> WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
                    else -> barSpace
                }) {
                    // Ogni pagina ritrova scorrimento e parti aperte quando ci si torna.
                    Box(area.fillMaxSize()) { pages.SaveableStateProvider("$shown $shownTab") {
                        when (shown) {
                            Screen.TABS -> when (shownTab ?: tab) {
                                Tab.VOLUME -> MixerScreen(state, mixer)
                                Tab.MUSIC -> MusicScreen(state, mixer)
                                Tab.SOUNDS -> SoundsScreen(state, mixer)
                                Tab.PCS -> PcsScreen(state, model::choose, model::disconnect, model::forget, { opened = Screen.SCAN }, model::pairWithCode)
                                Tab.SETTINGS -> settings(null)
                            }
                            Screen.WELCOME -> WelcomeScreen(state.found, { opened = Screen.SCAN }, model::pairWithCode, { opened = Screen.SETTINGS })
                            Screen.SCAN -> ScanScreen({ code -> model.pairWithQr(code).also { if (it) opened = null } }, { opened = null })
                            Screen.PAIRING -> lastPairing?.let { PairingScreen(it, model::confirmCode, model::cancelPairing) }
                            Screen.SETTINGS -> settings(back)
                            Screen.ABOUT -> AboutScreen({ license = it; opened = Screen.LICENSE }, { context.copy(model.readLog()) }, back)
                            Screen.LICENSE -> LicenseScreen(license, back)
                        }
                    } }
                }
            }
        }

        if (tabs) {
            if (rail) Rail(tab, { tab = it }, Modifier.align(Alignment.CenterEnd))
            else Bar(tab, { tab = it }, page.takeIf { glass }, barTop, Modifier.align(Alignment.BottomCenter).onGloballyPositioned {
                barTop = it.positionInParent()
                barSpace = with(density) { (constraints.maxHeight - barTop.y).toDp() }
            })
        }

        val snackbar = remember { SnackbarHostState() }
        SnackbarHost(snackbar, Modifier.align(Alignment.BottomCenter).padding(bottom = if (tabs && !rail) barSpace else 0.dp).then(if (tabs && !rail) Modifier else Modifier.safeDrawingPadding())) {
            Snackbar(it, shape = PillShape, containerColor = palette.raised, contentColor = palette.ink, actionColor = palette.primaryText)
        }
        state.notice?.let { notice ->
            LaunchedEffect(notice) {
                val forgotten = notice.forgotten
                val action = if (forgotten != null) "Annulla" else if (notice.opensUpdate) "Vedi" else null
                val result = snackbar.showSnackbar(notice.text, action, duration = if (action != null) SnackbarDuration.Long else SnackbarDuration.Short)
                if (result == SnackbarResult.ActionPerformed) {
                    if (forgotten != null) model.undoForget(forgotten)
                    else if (base == Screen.WELCOME) opened = Screen.SETTINGS
                    else tab = Tab.SETTINGS
                }
                model.dismissNotice(notice)
            }
        }
    }

    state.problem?.let { problem ->
        AlertDialog(
            onDismissRequest = model::dismissProblem,
            title = { Text("Collegamento non riuscito") },
            text = { Text(problem.text, style = MaterialTheme.typography.bodyLarge) },
            confirmButton = { TextButton(model::dismissProblem) { Text("Ho capito") } },
            dismissButton = problem.details?.let { details -> { TextButton({ context.copy(details) }) { Text("Copia dettagli") } } }
        )
    }
}

/** Barra a pillola che galleggia sulla pagina. */
@Composable
private fun Bar(tab: Tab, onTab: (Tab) -> Unit, backdrop: GraphicsLayer?, origin: Offset, modifier: Modifier) = Box(
    modifier.windowInsetsPadding(WindowInsets.navigationBars).padding(start = Space.m, end = Space.m, bottom = Space.sm), Alignment.Center
) {
    // Con lo sfondo sfocato serve la posizione della pillola, non quella del riquadro con i margini.
    var inner by remember { mutableStateOf(Offset.Zero) }
    Box(Modifier.widthIn(max = Sizes.content).fillMaxWidth().onGloballyPositioned { inner = it.positionInParent() }.clip(PillShape)) {
        if (backdrop != null) Backdrop(backdrop, origin + inner)
        Row(Modifier.fillMaxWidth().glass(PillShape, palette.glassBar, palette.surface).padding(Space.xs).selectableGroup()) {
            for (entry in Tab.entries) TabItem(entry, tab == entry, { onTab(entry) }, Modifier.weight(1f))
        }
    }
}

private val RailSpace = 112.dp

/** In orizzontale la barra diventa una colonna a destra, sotto il pollice. */
@Composable
private fun Rail(tab: Tab, onTab: (Tab) -> Unit, modifier: Modifier) = Column(
    modifier.windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.End + WindowInsetsSides.Vertical)).padding(Space.sm).width(88.dp)
        .glass(RoundedCornerShape(Radius.large), palette.glassBar, palette.surface).padding(Space.xs).selectableGroup(),
    Arrangement.spacedBy(Space.xs)
) { for (entry in Tab.entries) TabItem(entry, tab == entry, { onTab(entry) }, Modifier.fillMaxWidth().weight(1f, fill = false)) }

@Composable
private fun TabItem(entry: Tab, on: Boolean, onClick: () -> Unit, modifier: Modifier) = Column(
    modifier.clip(RoundedCornerShape(Radius.large)).background(if (on) palette.primarySoft else Color.Transparent)
        .selectable(on, role = Role.Tab, onClick = onClick).heightIn(min = 60.dp).padding(horizontal = Space.xs, vertical = Space.s),
    Arrangement.spacedBy(Space.xs, Alignment.CenterVertically), Alignment.CenterHorizontally
) {
    val ink = if (on) palette.primaryText else palette.ink
    Icon(entry.icon, null, Modifier.size(Sizes.icon), ink)
    // Cinque voci in poco spazio: oltre una certa misura i nomi si taglierebbero.
    val density = LocalDensity.current
    CompositionLocalProvider(LocalDensity provides Density(density.density, density.fontScale.coerceAtMost(1.2f))) {
        Text(entry.label, style = MaterialTheme.typography.labelMedium, color = ink, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

private fun Context.copy(text: String) {
    getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("PulsantPC", text))
    // Da Android 13 la conferma la mostra già il sistema.
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) Toast.makeText(this, "Copiato", Toast.LENGTH_SHORT).show()
}
