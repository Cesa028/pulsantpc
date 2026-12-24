package com.cesa028.pulsantpc.net

import java.net.URLDecoder
import java.util.Base64

data class PcAddress(val ip: String, val port: Int) {
    override fun toString() = "$ip:$port"

    companion object {
        const val DEFAULT_PORT = 47810

        /** Accetta solo indirizzi di rete locale, con porta facoltativa. */
        fun parse(text: String): PcAddress? {
            val parts = text.trim().split(':')
            if (parts.size > 2) return null
            val numbers = parts[0].split('.').map { piece ->
                piece.takeIf { it.length in 1..3 && it.all { c -> c in '0'..'9' } }?.toInt()?.takeIf { it <= 255 } ?: return null
            }
            if (numbers.size != 4 || !isLocal(numbers[0], numbers[1])) return null
            val port = if (parts.size == 2) parts[1].toIntOrNull() ?: return null else DEFAULT_PORT
            return if (port in 1..65535) PcAddress(numbers.joinToString("."), port) else null
        }

        private fun isLocal(a: Int, b: Int) = a == 10 || (a == 172 && b in 16..31) || (a == 192 && b == 168)
    }
}

/** Contenuto del codice QR mostrato dal PC. */
class PairingQr(val hostId: String, val name: String, val addresses: List<PcAddress>, val fingerprint: ByteArray, val token: ByteArray) {
    companion object {
        private const val PREFIX = "pulsantpc://pair?"

        fun parse(text: String): PairingQr? {
            if (!text.startsWith(PREFIX) || text.length > 1000) return null
            return try {
                val fields = text.removePrefix(PREFIX).split('&').associate { it.substringBefore('=') to it.substringAfter('=', "") }
                val addresses = fields["h"].orEmpty().split(',').mapNotNull(PcAddress::parse)
                val fingerprint = Base64.getUrlDecoder().decode(fields["f"].orEmpty())
                val token = Base64.getUrlDecoder().decode(fields["t"].orEmpty())
                val hostId = fields["id"].orEmpty()
                val valid = fields["v"] == "1" && hostId.length in 1..64 && addresses.isNotEmpty() && fingerprint.size == 32 && token.size == 16
                if (valid) PairingQr(hostId, URLDecoder.decode(fields["n"].orEmpty().replace("+", "%2B"), "UTF-8").take(40), addresses.take(4), fingerprint, token) else null
            } catch (_: IllegalArgumentException) {
                null
            }
        }
    }
}
