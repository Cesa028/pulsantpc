package com.cesa028.pulsantpc

import android.app.Application
import android.graphics.BitmapFactory
import android.net.ConnectivityManager
import android.net.Network
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.cesa028.pulsantpc.net.FoundPc
import com.cesa028.pulsantpc.net.PairingQr
import com.cesa028.pulsantpc.net.PcAddress
import com.cesa028.pulsantpc.net.PcFinder
import com.cesa028.pulsantpc.net.PcSession
import com.cesa028.pulsantpc.net.PhoneIdentity
import com.cesa028.pulsantpc.net.Proofs
import com.cesa028.pulsantpc.net.RefusedException
import com.cesa028.pulsantpc.net.UpdateException
import com.cesa028.pulsantpc.net.Updater
import com.cesa028.pulsantpc.net.base64
import com.cesa028.pulsantpc.net.bytes
import com.cesa028.pulsantpc.net.randomBytes
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException

data class VolumeItem(val id: String, val name: String, val volume: Float, val muted: Boolean)
data class Volumes(val master: VolumeItem?, val apps: List<VolumeItem>)

/** Una canzone o un video sul PC. @param art copertina da cercare in [UiState.arts] */
data class Player(
    val id: String, val app: String, val title: String, val artist: String, val playing: Boolean,
    val canToggle: Boolean, val canPrevious: Boolean, val canNext: Boolean, val art: String?
)

fun Sounds.asVolume() = VolumeItem(MainViewModel.SOUNDS, "Suoni", volume, false)

/** Le sole richieste possibili sulla musica. */
enum class MediaAction(val message: String) { PLAY("media.play"), PAUSE("media.pause"), NEXT("media.next"), PREVIOUS("media.previous") }

/** Un tasto della soundboard. Il suono sta sul PC, qui arriva solo il nome. */
data class Sound(val id: String, val name: String)
data class SoundPage(val id: String, val name: String, val sounds: List<Sound>)

/**
 * @param pages null finché il PC non risponde
 * @param noOutput il PC non ha cuffie o casse da cui far sentire i suoni
 */
data class Sounds(
    val pages: List<SoundPage>? = null, val playing: Set<String> = emptySet(), val volume: Float = 1f, val noOutput: Boolean = false,
    /** Falso se sul PC c'è una versione senza suoni. */
    val supported: Boolean = true
)

enum class Link { CONNECTING, ONLINE, UNREACHABLE }

sealed interface Pairing {
    data class Working(val name: String) : Pairing
    data class Compare(val name: String, val code: String, val confirmed: Boolean) : Pairing
}

/** @param details testo tecnico da copiare, mai mostrato direttamente */
data class Problem(val text: String, val details: String? = null)

/** Avviso breve in basso. Se il PC è stato dimenticato, si può annullare. */
class Notice(val text: String, val forgotten: SavedPc? = null, val opensUpdate: Boolean = false)

/**
 * @param progress da 0 a 1 mentre si scarica
 * @param file già verificato e pronto da installare
 */
data class Updates(
    val available: Updater.Update? = null, val checking: Boolean = false, val message: String? = null,
    val progress: Float? = null, val file: File? = null, val lastCheck: Long = 0
)

/** @param pc PC in uso; null se il telefono è scollegato */
data class UiState(
    val pc: SavedPc? = null,
    val pcs: List<SavedPc> = emptyList(),
    val notice: Notice? = null,
    val link: Link = Link.CONNECTING,
    val volumes: Volumes? = null,
    val icons: Map<String, ImageBitmap> = emptyMap(),
    /** null finché il PC non risponde */
    val players: List<Player>? = null,
    val arts: Map<String, ImageBitmap> = emptyMap(),
    /** Falso se sul PC c'è una versione senza musica. */
    val mediaSupported: Boolean = true,
    val sounds: Sounds = Sounds(),
    val updates: Updates = Updates(),
    val found: List<FoundPc> = emptyList(),
    val pairing: Pairing? = null,
    val problem: Problem? = null,
    val preferences: Preferences = Preferences()
)

class MainViewModel(app: Application) : AndroidViewModel(app) {
    private val storage = Storage(app)
    private val log = AppLog(app)
    private val identity = PhoneIdentity()
    private val finder = PcFinder(app)
    private val network = app.getSystemService(ConnectivityManager::class.java)

    private val _state = MutableStateFlow(UiState(pc = storage.current, pcs = storage.pcs, preferences = storage.preferences, updates = Updates(lastCheck = storage.lastUpdateCheck)))
    val state: StateFlow<UiState> = _state

    private var active = false
    private var searchJob: Job? = null
    private var linkJob: Job? = null
    private var pairingJob: Job? = null
    private var userAnswer: CompletableDeferred<Unit>? = null
    private var session: PcSession? = null
    private val retryNow = Channel<Unit>(Channel.CONFLATED)

    // Ultimo stato ricevuto e comandi in attesa: durante il trascinamento comanda il dito.
    private var received: Volumes? = null
    private var receivedSoundVolume = 1f
    private val editedAt = mutableMapOf<String, Long>()
    private var settleJob: Job? = null
    private val sender = LevelSender(viewModelScope) { id, level ->
        if (id == SOUNDS) session?.send("sound.volume") { put("value", level.toDouble()) }
        else session?.send("volume.set") { put("id", id); put("value", level.toDouble()) }
    }
    private var updateJob: Job? = null

    private val networkWatcher = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            retryNow.trySend(Unit)
        }
    }

    init {
        network.registerDefaultNetworkCallback(networkWatcher)
    }

    override fun onCleared() {
        network.unregisterNetworkCallback(networkWatcher)
        session?.close()
    }

    /** L'app resta collegata solo mentre è visibile. */
    fun setActive(value: Boolean) {
        if (active == value) return
        active = value
        if (value) {
            searchJob = viewModelScope.launch {
                finder.search().collect { list ->
                    _state.update { it.copy(found = list) }
                    if (list.any { pc -> pc.hostId == _state.value.pc?.hostId }) retryNow.trySend(Unit)
                }
            }
            if (_state.value.pc != null) startLink()
            checkQuietly()
        } else {
            searchJob?.cancel()
            stopLink()
        }
    }

    // ---------- Abbinamento ----------

    fun pairWithQr(text: String): Boolean {
        val qr = PairingQr.parse(text) ?: return false
        startPairing(qr.name) {
            val session = openFirst(qr.addresses, qr.fingerprint)
            try {
                session.send("pair.qr") {
                    put("name", phoneName())
                    put("publicKey", identity.publicKey.base64())
                    put("token", qr.token.base64())
                    put("sig", identity.sign(Proofs.pairPayload(session.fingerprint, session.nonce, qr.token)).base64())
                }
                finishPairing(session, session.expect("pair.ok"), qr.addresses)
            } finally {
                session.close()
            }
        }
        return true
    }

    fun pairWithCode(address: PcAddress, name: String) = startPairing(name) {
        val session = PcSession.open(address, null)
        try {
            val publicKey = identity.publicKey
            session.send("pair.begin") {
                put("name", phoneName())
                put("publicKey", publicKey.base64())
                put("sig", identity.sign(Proofs.pairPayload(session.fingerprint, session.nonce, ByteArray(0))).base64())
            }
            val commit = session.expect("pair.commit").bytes("commit")
            val nonce = randomBytes(Proofs.NONCE_SIZE)
            session.send("pair.nonce") { put("nonce", nonce.base64()) }
            val hostNonce = session.expect("pair.reveal").bytes("nonce")
            if (!Proofs.commitment(hostNonce).contentEquals(commit)) throw IOException("Il PC non ha rispettato il protocollo")

            val code = Proofs.shortCode(session.fingerprint, publicKey, nonce, hostNonce)
            val pcName = session.hello.optString("name", name).take(40)
            _state.update { it.copy(pairing = Pairing.Compare(pcName, code, confirmed = false)) }
            val answer = CompletableDeferred<Unit>().also { userAnswer = it }
            // Se il PC rifiuta mentre si confronta il codice, lo si scopre subito.
            val outcome = viewModelScope.launch(Dispatchers.IO) { answer.await(); session.send("pair.confirm") }
            try {
                val ok = session.expect("pair.ok", timeoutMillis = 130_000)
                if (!answer.isCompleted) throw IOException("Il PC non ha rispettato il protocollo")
                finishPairing(session, ok, listOf(address))
            } finally {
                outcome.cancel()
            }
        } finally {
            session.close()
        }
    }

    fun confirmCode() {
        _state.update { state -> state.copy(pairing = (state.pairing as? Pairing.Compare)?.copy(confirmed = true) ?: state.pairing) }
        userAnswer?.complete(Unit)
    }

    fun cancelPairing() {
        pairingJob?.cancel()
        _state.update { it.copy(pairing = null) }
    }

    private fun startPairing(name: String, steps: suspend () -> Unit) {
        if (pairingJob?.isActive == true) return
        _state.update { it.copy(pairing = Pairing.Working(name), problem = null) }
        pairingJob = viewModelScope.launch {
            try {
                withContext(Dispatchers.IO) { steps() }
                _state.update { it.copy(pairing = null, link = Link.CONNECTING) }
                notify("Collegamento salvato")
                // Se si era collegati a un altro PC, si passa a quello nuovo.
                stopLink()
                clearVolumes()
                startLink()
            } catch (refused: RefusedException) {
                failPairing(refused, when (refused.reason) {
                    "pairing_closed" -> "Sul PC premi «Collega un telefono», poi riprova."
                    "token_expired" -> "Il codice è scaduto. Inquadra quello nuovo sul PC."
                    "rejected" -> "Collegamento rifiutato sul PC."
                    else -> "Il PC non ha accettato il collegamento. Riprova."
                })
            } catch (error: JSONException) {
                failPairing(error, "Il PC ha dato una risposta incomprensibile. Aggiorna PulsantPC sul PC e sul telefono.")
            } catch (error: IOException) {
                failPairing(error, "Non riesco a raggiungere il PC. Controlla che telefono e PC siano sulla stessa rete e che il firewall consenta PulsantPC.")
            }
        }
    }

    private fun failPairing(error: Exception, text: String) {
        log.write("Abbinamento non riuscito: ${error.describe()}")
        _state.update { it.copy(pairing = null, problem = Problem(text, log.read())) }
    }

    private fun finishPairing(session: PcSession, ok: JSONObject, addresses: List<PcAddress>) {
        val pc = SavedPc(session.hello.getString("hostId"), session.hello.getString("name").take(40), ok.getString("deviceId"), session.fingerprint, addresses)
        use(pc)
    }

    // ---------- PC salvati ----------

    /** Passa a un PC già abbinato, senza ripetere il collegamento con il QR. */
    fun choose(pc: SavedPc) {
        stopLink()
        clearVolumes()
        use(pc)
        startLink()
    }

    /** Lascia il PC ma lo tiene in elenco. Riaprendo l'app non ci si ricollega da soli. */
    fun disconnect() {
        val pc = _state.value.pc ?: return
        leave()
        notify("Scollegato da ${pc.name}")
    }

    fun forget(pc: SavedPc) {
        if (_state.value.pc?.hostId == pc.hostId) leave()
        save(_state.value.pcs.filter { it.hostId != pc.hostId })
        _state.update { it.copy(notice = Notice("${pc.name} dimenticato", pc)) }
    }

    fun undoForget(pc: SavedPc) = save(_state.value.pcs.filter { it.hostId != pc.hostId } + pc)

    private fun leave() {
        stopLink()
        clearVolumes()
        storage.currentId = null
        _state.update { it.copy(pc = null) }
    }

    /** Aggiunge o aggiorna il PC e lo rende quello in uso. */
    private fun use(pc: SavedPc) {
        val known = _state.value.pcs
        save(if (known.any { it.hostId == pc.hostId }) known.map { if (it.hostId == pc.hostId) pc else it } else known + pc)
        storage.currentId = pc.hostId
        _state.update { it.copy(pc = pc) }
    }

    private fun save(pcs: List<SavedPc>) {
        storage.pcs = pcs
        _state.update { it.copy(pcs = pcs) }
    }

    // ---------- Collegamento ----------

    fun retry() {
        retryNow.trySend(Unit)
    }

    private fun startLink() {
        if (!active || linkJob?.isActive == true) return
        _state.update { it.copy(link = Link.CONNECTING) }
        linkJob = viewModelScope.launch {
            var failures = 0
            while (true) {
                val pc = _state.value.pc ?: return@launch
                try {
                    withContext(Dispatchers.IO) { connect(pc) { failures = 0 } }
                } catch (refused: RefusedException) {
                    if (refused.reason == "not_paired" || refused.reason == "bad_signature") {
                        log.write("${pc.name}: ${refused.describe()}")
                        // Si è già dentro linkJob: leave() lo annulla, ma il resto del blocco non sospende più.
                        leave()
                        save(_state.value.pcs.filter { it.hostId != pc.hostId })
                        _state.update { it.copy(problem = Problem("Questo telefono è stato rimosso da ${pc.name}. Per usarlo di nuovo ripeti il collegamento.")) }
                        return@launch
                    }
                } catch (error: IOException) {
                    log.write("${pc.name}: ${error.describe()}") // si riprova sotto
                } catch (error: JSONException) {
                    log.write("${pc.name}: ${error.describe()}")
                }
                failures++
                _state.update { it.copy(link = if (failures >= 3) Link.UNREACHABLE else Link.CONNECTING) }
                // Attesa crescente, interrotta se torna la rete o se il PC ricompare.
                withTimeoutOrNull((500L shl failures.coerceAtMost(4)).coerceAtMost(6_000)) { retryNow.receive() }
                delay(150)
            }
        }
    }

    private fun stopLink() {
        linkJob?.cancel()
        session?.close()
        session = null
    }

    private suspend fun connect(pc: SavedPc, onReady: () -> Unit) {
        val discovered = _state.value.found.filter { it.hostId == pc.hostId }.map { it.address }
        val addresses = (discovered + pc.addresses).distinct()
        val current = openFirst(addresses, pc.fingerprint)
        try {
            current.send("auth") {
                put("deviceId", pc.deviceId)
                put("sig", identity.sign(Proofs.authPayload(pc.hostId, pc.fingerprint, current.nonce)).base64())
            }
            val ready = current.expect("session.ready")
            withContext(Dispatchers.Main) {
                session = current
                onReady()
                val updated = pc.with(ready.optString("name", pc.name).take(40), addresses.take(4))
                use(updated)
                val features = ready.optJSONArray("features") ?: JSONArray()
                val known = (0 until features.length()).map(features::optString)
                _state.update { it.copy(link = Link.ONLINE, mediaSupported = "media" in known, sounds = it.sounds.copy(supported = "sounds" in known)) }
            }
            while (true) handle(current.receive())
        } finally {
            current.close()
            if (session === current) session = null
        }
    }

    private suspend fun openFirst(addresses: List<PcAddress>, fingerprint: ByteArray): PcSession {
        var last: IOException? = null
        for (address in addresses) {
            try {
                return PcSession.open(address, fingerprint)
            } catch (error: IOException) {
                last = error
            }
        }
        throw last ?: IOException("Nessun indirizzo")
    }

    private suspend fun handle(message: JSONObject) {
        when (message.optString("t")) {
            "volume.state" -> {
                val apps = message.getJSONArray("apps")
                val volumes = Volumes(
                    message.optJSONObject("master")?.toVolume(),
                    (0 until apps.length()).map { apps.getJSONObject(it).toVolume() }
                )
                withContext(Dispatchers.Main) {
                    received = volumes
                    showVolumes()
                }
            }
            "icon" -> {
                val data = message.bytes("png")
                val image = BitmapFactory.decodeByteArray(data, 0, data.size)?.asImageBitmap() ?: return
                _state.update { it.copy(icons = it.icons + (message.getString("id") to image)) }
            }
            "sound.board" -> {
                val pages = message.getJSONArray("pages").objects().map { page ->
                    SoundPage(page.getString("id"), page.getString("name"), page.getJSONArray("sounds").objects().map { Sound(it.getString("id"), it.getString("name")) })
                }
                _state.update { it.copy(sounds = it.sounds.copy(pages = pages)) }
            }
            "sound.now" -> {
                val list = message.getJSONArray("playing")
                val playing = (0 until list.length()).map(list::getString).toSet()
                val volume = message.getDouble("volume").toFloat()
                withContext(Dispatchers.Main) {
                    receivedSoundVolume = volume
                    _state.update { it.copy(sounds = it.sounds.copy(playing = playing, noOutput = message.getBoolean("noOutput"))) }
                    showVolumes()
                }
            }
            "media.state" -> {
                val list = message.getJSONArray("players")
                val players = list.objects().map { it.toPlayer() }
                // Il PC rimanda una copertina ogni volta che ricompare: qui restano solo quelle in uso.
                val used = players.mapNotNull { it.art }.toSet()
                _state.update { it.copy(players = players, arts = it.arts.filterKeys(used::contains)) }
            }
            "art" -> {
                val data = message.bytes("jpeg")
                val image = BitmapFactory.decodeByteArray(data, 0, data.size)?.asImageBitmap() ?: return
                _state.update { it.copy(arts = it.arts + (message.getString("id") to image)) }
            }
        }
    }

    private fun JSONArray.objects() = (0 until length()).map(::getJSONObject)

    private fun JSONObject.toPlayer() = Player(
        getString("id"), getString("app"), getString("title"), getString("artist"), getBoolean("playing"),
        getBoolean("canToggle"), getBoolean("canPrevious"), getBoolean("canNext"), if (isNull("art")) null else getString("art")
    )

    private fun JSONObject.toVolume() = VolumeItem(getString("id"), getString("name"), getDouble("volume").toFloat(), getBoolean("muted"))

    // ---------- Volume ----------

    fun setVolume(id: String, value: Float) {
        edit(id) { it.copy(volume = value) }
        sender.set(id, value)
        settleSoon()
    }

    fun setMuted(id: String, muted: Boolean) {
        edit(id) { it.copy(muted = muted) }
        session?.send("mute.set") { put("id", id); put("muted", muted) }
        settleSoon()
    }

    /** Finito il gesto, vale di nuovo quello che dice il PC. */
    private fun settleSoon() {
        settleJob?.cancel()
        settleJob = viewModelScope.launch {
            delay(HOLD_MILLIS + 50)
            showVolumes()
        }
    }

    private fun edit(id: String, change: (VolumeItem) -> VolumeItem) {
        editedAt[id] = SystemClock.elapsedRealtime()
        if (id == SOUNDS) return _state.update { it.copy(sounds = it.sounds.copy(volume = change(it.sounds.asVolume()).volume)) }
        _state.update { state ->
            val volumes = state.volumes ?: return@update state
            state.copy(volumes = Volumes(
                volumes.master?.let { if (it.id == id) change(it) else it },
                volumes.apps.map { if (it.id == id) change(it) else it }
            ))
        }
    }

    private fun showVolumes() {
        val now = SystemClock.elapsedRealtime()
        if (now - (editedAt[SOUNDS] ?: -HOLD_MILLIS) >= HOLD_MILLIS) _state.update { it.copy(sounds = it.sounds.copy(volume = receivedSoundVolume)) }
        val latest = received ?: return
        _state.update { state ->
            val shown = listOfNotNull(state.volumes?.master) + state.volumes?.apps.orEmpty()
            fun pick(item: VolumeItem) =
                if (now - (editedAt[item.id] ?: -HOLD_MILLIS) < HOLD_MILLIS) shown.find { it.id == item.id } ?: item else item
            state.copy(volumes = Volumes(latest.master?.let(::pick), latest.apps.map(::pick)))
        }
    }

    private fun clearVolumes() {
        received = null
        _state.update { it.copy(volumes = null, icons = emptyMap(), players = null, arts = emptyMap(), sounds = Sounds()) }
    }

    // ---------- Musica ----------

    fun media(id: String, action: MediaAction) {
        session?.send(action.message) { put("id", id) }
    }

    // ---------- Suoni ----------

    /** Tocca per far partire un suono, ritocca per fermarlo. */
    fun toggleSound(id: String) {
        session?.send(if (id in _state.value.sounds.playing) "sound.stop" else "sound.play") { put("id", id) }
    }

    fun stopSounds() {
        session?.send("sound.stopAll") {}
    }

    // ---------- Aggiornamenti ----------

    /** All'apertura, in silenzio: senza rete si riprova la volta dopo. */
    private fun checkQuietly() {
        if (!_state.value.preferences.checkUpdates || updateJob?.isActive == true) return
        if (System.currentTimeMillis() - storage.lastUpdateCheck < CHECK_EVERY_MILLIS) return
        updateJob = viewModelScope.launch {
            try {
                val update = findUpdate() ?: return@launch
                if (storage.announcedVersion == update.version) return@launch
                storage.announcedVersion = update.version
                _state.update { it.copy(notice = Notice("È uscita la versione ${update.version}", opensUpdate = true)) }
            } catch (error: UpdateException) {
                log.write("Controllo aggiornamenti: ${error.describe()}")
            }
        }
    }

    fun checkUpdates() {
        if (updateJob?.isActive == true) return
        updateJob = viewModelScope.launch {
            updates { it.copy(checking = true, message = "Controllo in corso...") }
            try {
                if (findUpdate() == null) updates { it.copy(message = "Hai già l'ultima versione.") }
            } catch (error: UpdateException) {
                updates { it.copy(message = error.message) }
            } finally {
                updates { it.copy(checking = false) }
            }
        }
    }

    private suspend fun findUpdate(): Updater.Update? {
        val update = withContext(Dispatchers.IO) { Updater.check(BuildConfig.VERSION_NAME) }
        storage.lastUpdateCheck = System.currentTimeMillis()
        updates { it.copy(available = update, lastCheck = storage.lastUpdateCheck, message = update?.let { found -> "È disponibile la versione ${found.version}." }) }
        return update
    }

    /** Scarica e verifica; poi è Android a chiedere conferma per installare. */
    fun downloadUpdate() {
        val update = _state.value.updates.available ?: return
        if (updateJob?.isActive == true) return
        updateJob = viewModelScope.launch {
            updates { it.copy(progress = 0f, message = "Scarico la versione ${update.version}...") }
            try {
                val file = withContext(Dispatchers.IO) {
                    Updater.download(update, File(getApplication<Application>().cacheDir, "update")) { part -> updates { it.copy(progress = part) } }
                }
                updates { it.copy(file = file, message = "File verificato. Android ti chiede conferma per installarlo.") }
            } catch (error: UpdateException) {
                updates { it.copy(message = error.message) }
            } finally {
                updates { it.copy(progress = null) }
            }
        }
    }

    fun cancelDownload() {
        updateJob?.cancel()
        updates { it.copy(message = "Scaricamento annullato.") }
    }

    private fun updates(change: (Updates) -> Updates) = _state.update { it.copy(updates = change(it.updates)) }

    // ---------- Varie ----------

    fun setPreferences(value: Preferences) {
        storage.preferences = value
        _state.update { it.copy(preferences = value) }
    }

    fun dismissProblem() = _state.update { it.copy(problem = null) }
    fun dismissNotice(notice: Notice) = _state.update { if (it.notice === notice) it.copy(notice = null) else it }
    fun readLog(): String = log.read()

    private fun notify(text: String) = _state.update { it.copy(notice = Notice(text)) }
    private fun Exception.describe() = "${javaClass.simpleName}: $message"

    private fun phoneName(): String {
        val chosen = Settings.Global.getString(getApplication<Application>().contentResolver, Settings.Global.DEVICE_NAME)
        return (chosen?.takeIf { it.isNotBlank() } ?: "${Build.MANUFACTURER} ${Build.MODEL}").take(40)
    }

    companion object {
        /** Volume della soundboard: non è un programma del mixer e ha un messaggio suo. */
        const val SOUNDS = "sounds"
        private const val HOLD_MILLIS = 600L
        private const val CHECK_EVERY_MILLIS = 15 * 60_000L
    }
}
