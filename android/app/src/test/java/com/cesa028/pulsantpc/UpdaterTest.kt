package com.cesa028.pulsantpc

import com.cesa028.pulsantpc.net.UpdateException
import com.cesa028.pulsantpc.net.Updater
import okhttp3.HttpUrl.Companion.toHttpUrl
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdaterTest {
    private val sha = "ab".repeat(32)

    private fun release(tag: String, digest: String = "sha256:$sha", address: String? = null, size: Long = 1000): JSONObject {
        val name = "PulsantPC-${tag.removePrefix("v")}.apk"
        return JSONObject().put("tag_name", tag).put("assets", JSONArray().put(
            JSONObject().put("name", name).put("size", size).put("digest", digest)
                .put("browser_download_url", address ?: "https://github.com/${Updater.REPOSITORY}/releases/download/$tag/$name")
        ))
    }

    @Test fun `riconosce una versione nuova`() {
        val update = Updater.pick(release("v0.10.0"), "0.4.0")!!
        assertEquals("0.10.0", update.version)
        assertEquals(sha, update.sha256)
    }

    @Test fun `ignora versioni uguali, vecchie o non definitive`() {
        assertNull(Updater.pick(release("v0.4.0"), "0.4.0"))
        assertNull(Updater.pick(release("v0.3.9"), "0.4.0"))
        assertNull(Updater.pick(release("v0.5.0").put("prerelease", true), "0.4.0"))
    }

    @Test fun `rifiuta file non verificabili`() {
        listOf(
            release("v0.5.0", digest = ""), release("v0.5.0", address = "https://esempio.it/PulsantPC-0.5.0.apk"),
            release("v0.5.0", size = 0), release("v0.5.0", size = 1L shl 40), release("v0.5.0").put("assets", JSONArray()), release("vecchia")
        ).forEach { assertThrows(UpdateException::class.java) { Updater.pick(it, "0.4.0") } }
    }

    @Test fun `solo indirizzi di GitHub`() {
        assertTrue(Updater.isTrusted("https://release-assets.githubusercontent.com/x".toHttpUrl()))
        listOf("http://github.com/x", "https://github.com.esempio.it/x", "https://github.com:8443/x").forEach { assertFalse(it, Updater.isTrusted(it.toHttpUrl())) }
    }
}
