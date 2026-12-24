package com.cesa028.pulsantpc

import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class LevelSenderTest {
    @Test
    fun `un secondo movimento poco dopo il primo arriva comunque`() {
        val sent = mutableListOf<Float>()
        runBlocking {
            val sender = LevelSender(this) { _, level -> sent += level }
            for ((step, pause) in listOf(0L, 10L, 40L, 100L, 300L, 600L).withIndex()) {
                delay(pause)
                sender.set("a", step / 10f)
                delay(60)
                assertEquals(step / 10f, sent.last())
            }
        }
    }

    @Test
    fun `trascinando arrivano pochi invii e sempre l'ultimo valore di ogni programma`() {
        val sent = mutableListOf<Pair<String, Float>>()
        runBlocking {
            val sender = LevelSender(this) { id, level -> sent += id to level }
            for (step in 1..100) {
                sender.set("a", step / 100f)
                if (step == 50) sender.set("b", 0.3f)
                delay(2)
            }
        }
        assertTrue(sent.size < 40)
        assertEquals(1f, sent.last { it.first == "a" }.second)
        assertEquals(0.3f, sent.last { it.first == "b" }.second)
    }
}
