package com.cesa028.pulsantpc.net

import android.annotation.SuppressLint
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.getOrElse
import kotlinx.coroutines.withTimeout
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/** Il PC ha rifiutato l'accesso: ritentare da soli non serve. */
class RefusedException(val reason: String) : IOException(reason)

/** Una connessione cifrata con il PC. */
class PcSession private constructor(private val socket: WebSocket, private val incoming: Channel<JSONObject>, val fingerprint: ByteArray) {
    lateinit var hello: JSONObject
        private set
    val nonce: ByteArray get() = hello.bytes("nonce")

    fun send(type: String, fill: JSONObject.() -> Unit = {}) {
        socket.send(JSONObject().put("t", type).apply(fill).toString())
    }

    /** Prossimo messaggio; IOException se la connessione cade. */
    suspend fun receive(): JSONObject {
        val message = incoming.receiveCatching().getOrElse { throw it as? IOException ?: IOException("Connessione chiusa", it) }
        if (message.optString("t") == "auth.failed") throw RefusedException(message.optString("reason"))
        return message
    }

    suspend fun expect(type: String, timeoutMillis: Long = 8_000): JSONObject = try {
        withTimeout(timeoutMillis) {
            var message = receive()
            while (message.optString("t") != type) message = receive()
            message
        }
    } catch (_: TimeoutCancellationException) {
        throw IOException("Nessuna risposta")
    }

    fun close() {
        // Se il PC non risponde alla chiusura, OkHttp libera comunque la connessione dopo un minuto.
        if (!socket.close(1000, null)) socket.cancel()
    }

    companion object {
        private val client = OkHttpClient.Builder()
            .connectTimeout(3, TimeUnit.SECONDS)
            .readTimeout(8, TimeUnit.SECONDS)
            .pingInterval(8, TimeUnit.SECONDS)
            .retryOnConnectionFailure(false)
            .build()

        /**
         * @param expected impronta del certificato del PC abbinato. Null solo durante l'abbinamento con codice,
         * dove l'impronta vista entra nel codice a 6 cifre che l'utente confronta.
         */
        suspend fun open(address: PcAddress, expected: ByteArray?): PcSession {
            val trust = PinnedTrust(expected)
            val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
            val incoming = Channel<JSONObject>(Channel.UNLIMITED)
            val opened = CompletableDeferred<Unit>()
            val socket = client.newBuilder()
                .sslSocketFactory(tls.socketFactory, trust)
                // Il nome non conta: il PC è riconosciuto dall'impronta del certificato.
                .hostnameVerifier { _, _ -> true }
                .build()
                .newWebSocket(Request.Builder().url("https://$address/ws").build(), object : WebSocketListener() {
                    override fun onOpen(webSocket: WebSocket, response: Response) {
                        opened.complete(Unit)
                    }

                    override fun onMessage(webSocket: WebSocket, text: String) {
                        try {
                            incoming.trySend(JSONObject(text))
                        } catch (_: JSONException) {
                            webSocket.cancel()
                        }
                    }

                    override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
                        webSocket.close(1000, null)
                        incoming.close()
                    }

                    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                        val error = t as? IOException ?: IOException(t)
                        opened.completeExceptionally(error)
                        incoming.close(error)
                    }
                })
            try {
                opened.await()
                return PcSession(socket, incoming, checkNotNull(trust.seen)).apply { hello = expect("hello") }
            } catch (error: Throwable) {
                socket.cancel()
                throw error
            }
        }
    }

    @SuppressLint("CustomX509TrustManager")
    private class PinnedTrust(private val expected: ByteArray?) : X509TrustManager {
        @Volatile var seen: ByteArray? = null

        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
            val fingerprint = Proofs.sha256(chain[0].encoded)
            if (expected != null && !fingerprint.contentEquals(expected)) throw CertificateException("Non è il PC abbinato")
            seen = fingerprint
        }

        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()
        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }
}

fun JSONObject.bytes(name: String): ByteArray = try {
    Base64.getDecoder().decode(getString(name))
} catch (error: Exception) {
    throw IOException("Risposta non valida", error)
}

fun ByteArray.base64(): String = Base64.getEncoder().encodeToString(this)
fun randomBytes(size: Int) = ByteArray(size).also { SecureRandom().nextBytes(it) }
