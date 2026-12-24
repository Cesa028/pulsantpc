package com.cesa028.pulsantpc.net

import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** Il messaggio si può mostrare così com'è. */
class UpdateException(message: String, cause: Throwable? = null) : Exception(message, cause)

/**
 * Legge l'ultima versione pubblicata su GitHub, la scarica e ne controlla nome, indirizzo, dimensione e impronta SHA-256.
 * La richiesta non contiene dati dell'utente. Android rifiuta comunque un'app firmata con una chiave diversa.
 */
object Updater {
    const val REPOSITORY = "Cesa028/pulsantpc"
    private const val MAX_SIZE = 150L * 1024 * 1024
    private const val MAX_ANSWER = 2L * 1024 * 1024
    private val hosts = setOf("api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com")
    private val tagPattern = Regex("""v?(\d{1,3})\.(\d{1,3})\.(\d{1,3})""")
    private val digestPattern = Regex("sha256:([0-9a-f]{64})")

    data class Update(val version: String, val file: String, val address: String, val size: Long, val sha256: String)

    private val client = OkHttpClient.Builder()
        .connectTimeout(10, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        // Vale anche per ogni reindirizzamento.
        .addNetworkInterceptor { chain ->
            if (!isTrusted(chain.request().url)) throw UntrustedException()
            chain.proceed(chain.request())
        }
        .build()

    private class UntrustedException : IOException()

    fun isTrusted(url: HttpUrl) = url.isHttps && url.port == 443 && url.host in hosts

    /** Null se non c'è niente di più nuovo. */
    fun check(current: String): Update? = friendly {
        get("https://api.github.com/repos/$REPOSITORY/releases/latest").use { answer ->
            if (answer.code == 404) return null // ancora nessuna versione pubblicata
            expect(answer)
            val source = answer.body.source()
            if (source.request(MAX_ANSWER + 1)) throw UpdateException("La risposta di GitHub non è leggibile. Riprova più tardi.")
            pick(JSONObject(source.readUtf8()), current)
        }
    }

    fun pick(release: JSONObject, current: String): Update? {
        if (release.optBoolean("draft") || release.optBoolean("prerelease")) return null
        val tag = release.optString("tag_name")
        val found = parse(tag) ?: throw UpdateException("L'ultima versione pubblicata ha un numero che non riconosco.")
        val installed = checkNotNull(parse(current))
        if (compareValuesBy(found, installed, { it[0] }, { it[1] }, { it[2] }) <= 0) return null

        val version = found.joinToString(".")
        val name = "PulsantPC-$version.apk"
        val address = "https://github.com/$REPOSITORY/releases/download/$tag/$name"
        val assets = release.optJSONArray("assets")
        val asset = (0 until (assets?.length() ?: 0)).mapNotNull { assets?.optJSONObject(it) }.find { it.optString("name") == name }
        val digest = asset?.let { digestPattern.matchEntire(it.optString("digest")) }
        val size = asset?.optLong("size") ?: 0
        if (digest == null || asset.optString("browser_download_url") != address || size !in 1..MAX_SIZE)
            throw UpdateException("La versione $version è uscita, ma non contiene un'app per Android verificabile.")
        return Update(version, name, address, size, digest.groupValues[1])
    }

    /** @return file già verificato */
    suspend fun download(update: Update, folder: File, onProgress: (Float) -> Unit): File {
        val job = currentCoroutineContext()
        val target = File(folder, update.file)
        val partial = File(folder, update.file + ".part")
        try {
            return friendly {
                folder.deleteRecursively() // niente resti di aggiornamenti passati
                if (!folder.mkdirs()) throw IOException("Cartella non creata")
                val hash = MessageDigest.getInstance("SHA-256")
                var length = 0L
                get(update.address).use { answer ->
                    expect(answer)
                    partial.outputStream().use { file ->
                        val input = answer.body.byteStream()
                        val buffer = ByteArray(128 * 1024)
                        while (true) {
                            job.ensureActive()
                            val count = input.read(buffer)
                            if (count < 0) break
                            length += count
                            if (length > update.size) throw UpdateException("Il file ricevuto è più grande del previsto: non lo uso.")
                            file.write(buffer, 0, count)
                            hash.update(buffer, 0, count)
                            onProgress(length.toFloat() / update.size)
                        }
                    }
                }
                val sha256 = hash.digest().joinToString("") { "%02x".format(it) }
                if (length != update.size || sha256 != update.sha256) throw UpdateException("Il file scaricato è incompleto o alterato: non lo installo. Riprova.")
                if (!partial.renameTo(target)) throw IOException("File non spostato")
                target
            }
        } finally {
            partial.delete()
        }
    }

    private fun parse(version: String) = tagPattern.matchEntire(version)?.groupValues?.drop(1)?.map(String::toInt)

    private fun get(address: String): Response = client.newCall(
        Request.Builder().url(address.toHttpUrl()).header("User-Agent", "PulsantPC-updater").build()
    ).execute()

    private fun expect(answer: Response) {
        if (answer.code != 200) throw UpdateException("GitHub non risponde come previsto (codice ${answer.code}). Riprova più tardi.")
    }

    private inline fun <T> friendly(work: () -> T): T = try {
        work()
    } catch (error: UntrustedException) {
        throw UpdateException("L'indirizzo dell'aggiornamento non è attendibile: non lo scarico.", error)
    } catch (error: IOException) {
        throw UpdateException("Aggiornamento non riuscito. Controlla la connessione a Internet e lo spazio libero, poi riprova.", error)
    } catch (error: JSONException) {
        throw UpdateException("La risposta di GitHub non è leggibile. Riprova più tardi.", error)
    }
}
