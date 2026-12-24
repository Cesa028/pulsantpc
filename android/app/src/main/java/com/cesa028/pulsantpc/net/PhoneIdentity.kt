package com.cesa028.pulsantpc.net

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.Signature
import java.security.spec.ECGenParameterSpec

/** Chiave del telefono. Resta nell'Android Keystore: nemmeno l'app può leggerla, solo usarla. */
class PhoneIdentity {
    private val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

    val publicKey: ByteArray
        @Synchronized get() {
            if (!store.containsAlias(ALIAS)) create()
            return store.getCertificate(ALIAS).publicKey.encoded
        }

    fun sign(payload: ByteArray): ByteArray = Signature.getInstance("SHA256withECDSA").run {
        initSign(store.getKey(ALIAS, null) as PrivateKey)
        update(payload)
        sign()
    }

    private fun create() {
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN)
            .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
            .setDigests(KeyProperties.DIGEST_SHA256)
            .build()
        KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply { initialize(spec) }.generateKeyPair()
    }

    private companion object {
        const val ALIAS = "pulsantpc-telefono"
    }
}
