package com.cesa028.pulsantpc.net

import java.io.ByteArrayOutputStream
import java.security.MessageDigest

/** Prove crittografiche condivise con il PC (vedi docs/protocollo.md). */
object Proofs {
    const val NONCE_SIZE = 32

    fun authPayload(hostId: String, fingerprint: ByteArray, nonce: ByteArray) =
        join("PulsantPC-auth-v1", hostId.toByteArray(), fingerprint, nonce)

    fun pairPayload(fingerprint: ByteArray, nonce: ByteArray, token: ByteArray) =
        join("PulsantPC-pair-v1", fingerprint, nonce, token)

    fun commitment(hostNonce: ByteArray): ByteArray = sha256(join("PulsantPC-commit-v1", hostNonce))

    fun shortCode(fingerprint: ByteArray, publicKey: ByteArray, clientNonce: ByteArray, hostNonce: ByteArray): String {
        val hash = sha256(join("PulsantPC-code-v1", fingerprint, publicKey, clientNonce, hostNonce))
        val number = hash.take(6).fold(0L) { total, byte -> (total shl 8) or (byte.toLong() and 0xFF) }
        return (number % 1_000_000).toString().padStart(6, '0')
    }

    fun sha256(data: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(data)

    private fun join(label: String, vararg parts: ByteArray): ByteArray {
        val out = ByteArrayOutputStream()
        for (part in listOf(label.toByteArray(), *parts)) {
            out.write(part.size shr 8)
            out.write(part.size and 0xFF)
            out.write(part)
        }
        return out.toByteArray()
    }
}
