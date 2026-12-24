package com.cesa028.pulsantpc

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Manda i volumi al PC senza intasarlo: al massimo 30 invii al secondo, sempre con l'ultimo valore.
 * L'ultimo valore scelto parte sempre, anche se il dito riprende subito dopo una pausa.
 */
class LevelSender(private val scope: CoroutineScope, private val send: (String, Float) -> Unit) {
    private val waiting = linkedMapOf<String, Float>()
    private var job: Job? = null

    fun set(id: String, level: Float) {
        waiting[id] = level
        if (job?.isActive == true) return
        // Qui dentro non va aggiunta nessun'altra attesa: finché dura, i valori nuovi resterebbero fermi.
        job = scope.launch {
            while (waiting.isNotEmpty()) {
                val batch = waiting.toMap()
                waiting.clear()
                for ((target, value) in batch) send(target, value)
                delay(33)
            }
        }
    }
}
