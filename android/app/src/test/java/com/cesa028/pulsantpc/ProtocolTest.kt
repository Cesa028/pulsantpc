package com.cesa028.pulsantpc

import com.cesa028.pulsantpc.net.PairingQr
import com.cesa028.pulsantpc.net.PcAddress
import com.cesa028.pulsantpc.net.Proofs
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test
import java.util.Base64

class ProtocolTest {
    private fun fill(value: Byte, length: Int) = ByteArray(length) { value }

    /** Stesso valore verificato nei test del PC. */
    @Test fun `codice uguale a quello del PC`() =
        assertEquals("914541", Proofs.shortCode(fill(1, 32), fill(2, 91), fill(3, 32), fill(4, 32)))

    @Test fun `solo indirizzi locali`() {
        assertEquals(PcAddress("192.168.1.20", 47810), PcAddress.parse(" 192.168.1.20 "))
        assertEquals(PcAddress("10.0.2.2", 47890), PcAddress.parse("10.0.2.2:47890"))
        listOf("8.8.8.8", "100.90.1.1", "192.168.1", "192.168.1.300", "esempio.it", "192.168.1.2:0", "", "192.168.1.2:99999").forEach { assertNull(it, PcAddress.parse(it)) }
    }

    @Test fun `lettura del QR`() {
        val encode = Base64.getUrlEncoder().withoutPadding()
        val f = encode.encodeToString(fill(7, 32))
        val t = encode.encodeToString(fill(9, 16))
        val qr = PairingQr.parse("pulsantpc://pair?v=1&id=abc&n=PC%20di%20Prova&h=192.168.1.5:47810,8.8.8.8:1&f=$f&t=$t")
        assertNotNull(qr)
        assertEquals("PC di Prova", qr!!.name)
        assertEquals(listOf(PcAddress("192.168.1.5", 47810)), qr.addresses)
        listOf("https://esempio.it", "pulsantpc://pair?v=2&id=abc&h=192.168.1.5&f=$f&t=$t", "pulsantpc://pair?v=1&id=abc&h=192.168.1.5&f=corta&t=$t", "pulsantpc://pair?%%%")
            .forEach { assertNull(PairingQr.parse(it)) }
    }
}
