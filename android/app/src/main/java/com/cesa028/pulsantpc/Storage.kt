package com.cesa028.pulsantpc

import android.content.Context
import androidx.core.content.edit
import com.cesa028.pulsantpc.net.PcAddress
import com.cesa028.pulsantpc.net.base64
import com.cesa028.pulsantpc.net.bytes
import org.json.JSONArray
import org.json.JSONObject

/** @param addresses il primo è l'ultimo che ha funzionato */
class SavedPc(val hostId: String, val name: String, val deviceId: String, val fingerprint: ByteArray, val addresses: List<PcAddress>) {
    fun with(name: String = this.name, addresses: List<PcAddress> = this.addresses) = SavedPc(hostId, name, deviceId, fingerprint, addresses)
}

enum class ThemeChoice(val label: String) { SYSTEM("Sistema"), LIGHT("Chiaro"), DARK("Scuro") }

data class Preferences(val vibrate: Boolean = true, val keepScreenOn: Boolean = false, val theme: ThemeChoice = ThemeChoice.SYSTEM, val glass: Boolean = true, val checkUpdates: Boolean = true)

class Storage(context: Context) {
    private val prefs = context.getSharedPreferences("pulsantpc", Context.MODE_PRIVATE)

    init {
        // La versione 0.1 ricordava un solo PC.
        prefs.getString("pc", null)?.let { old ->
            decode("[$old]").firstOrNull()?.let { pcs = listOf(it); currentId = it.hostId }
            prefs.edit { remove("pc") }
        }
    }

    var pcs: List<SavedPc>
        get() = decode(prefs.getString("pcs", null) ?: "[]")
        set(value) = prefs.edit {
            putString("pcs", JSONArray(value.map { pc ->
                JSONObject()
                    .put("hostId", pc.hostId).put("name", pc.name).put("deviceId", pc.deviceId)
                    .put("fingerprint", pc.fingerprint.base64())
                    .put("addresses", JSONArray(pc.addresses.map { it.toString() }))
            }).toString())
        }

    /** PC a cui ricollegarsi all'apertura. Null dopo "Scollega". */
    var currentId: String?
        get() = prefs.getString("current", null)
        set(value) = prefs.edit { putString("current", value) }

    val current: SavedPc? get() = pcs.find { it.hostId == currentId }

    private fun decode(text: String): List<SavedPc> = try {
        JSONArray(text).objects().map { saved ->
            val list = saved.getJSONArray("addresses")
            SavedPc(saved.getString("hostId"), saved.getString("name"), saved.getString("deviceId"), saved.bytes("fingerprint"),
                (0 until list.length()).mapNotNull { PcAddress.parse(list.getString(it)) })
        }
    } catch (_: Exception) {
        emptyList() // dati illeggibili: si ripete l'abbinamento
    }

    private fun JSONArray.objects() = (0 until length()).map(::getJSONObject)

    var preferences: Preferences
        get() = Preferences(
            prefs.getBoolean("vibrate", true),
            prefs.getBoolean("keepScreenOn", false),
            ThemeChoice.entries.find { it.name == prefs.getString("theme", null) } ?: ThemeChoice.SYSTEM,
            prefs.getBoolean("glass", true),
            prefs.getBoolean("checkUpdates", true)
        )
        set(value) = prefs.edit {
            putBoolean("vibrate", value.vibrate)
            putBoolean("keepScreenOn", value.keepScreenOn)
            putString("theme", value.theme.name)
            putBoolean("glass", value.glass)
            putBoolean("checkUpdates", value.checkUpdates)
        }

    var lastUpdateCheck: Long
        get() = prefs.getLong("lastUpdateCheck", 0)
        set(value) = prefs.edit { putLong("lastUpdateCheck", value) }

    /** Ultima versione nuova già segnalata: non si avvisa due volte. */
    var announcedVersion: String?
        get() = prefs.getString("announcedVersion", null)
        set(value) = prefs.edit { putString("announcedVersion", value) }
}
