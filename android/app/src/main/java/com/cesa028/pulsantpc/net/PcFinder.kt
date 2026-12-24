package com.cesa028.pulsantpc.net

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import java.net.Inet4Address

data class FoundPc(val hostId: String, val name: String, val address: PcAddress)

/** Cerca i PC sulla rete locale. Il flusso emette l'elenco aggiornato finché viene ascoltato. */
class PcFinder(context: Context) {
    private val nsd = context.getSystemService(NsdManager::class.java)

    @Suppress("DEPRECATION") // resolveService funziona su tutte le versioni da Android 8 in poi
    fun search(): Flow<List<FoundPc>> = callbackFlow {
        val lock = Any()
        val found = linkedMapOf<String, FoundPc>()
        val waiting = ArrayDeque<NsdServiceInfo>()
        var resolving = false

        // Android risolve un solo servizio per volta.
        fun resolveNext() {
            val next = synchronized(lock) {
                if (resolving) return
                (waiting.removeFirstOrNull() ?: return).also { resolving = true }
            }
            fun done() {
                synchronized(lock) { resolving = false }
                resolveNext()
            }
            nsd.resolveService(next, object : NsdManager.ResolveListener {
                override fun onResolveFailed(info: NsdServiceInfo, error: Int) = done()
                override fun onServiceResolved(info: NsdServiceInfo) {
                    val id = info.attributes["id"]?.toString(Charsets.UTF_8)
                    val address = info.localAddress()?.let { PcAddress.parse("$it:${info.port}") }
                    if (id != null && address != null) {
                        val all = synchronized(lock) {
                            found[info.serviceName] = FoundPc(id, next.serviceName, address)
                            found.values.toList()
                        }
                        trySend(all)
                    }
                    done()
                }
            })
        }

        val listener = object : NsdManager.DiscoveryListener {
            override fun onServiceFound(info: NsdServiceInfo) {
                synchronized(lock) { waiting += info }
                resolveNext()
            }

            override fun onServiceLost(info: NsdServiceInfo) {
                trySend(synchronized(lock) {
                    found.remove(info.serviceName)
                    found.values.toList()
                })
            }

            override fun onDiscoveryStarted(type: String) = Unit
            override fun onDiscoveryStopped(type: String) = Unit
            override fun onStartDiscoveryFailed(type: String, error: Int) = Unit
            override fun onStopDiscoveryFailed(type: String, error: Int) = Unit
        }
        trySend(emptyList())
        nsd.discoverServices("_pulsantpc._tcp", NsdManager.PROTOCOL_DNS_SD, listener)
        awaitClose {
            try {
                nsd.stopServiceDiscovery(listener)
            } catch (_: IllegalArgumentException) { /* la ricerca non era partita */ }
        }
    }

    @Suppress("DEPRECATION")
    private fun NsdServiceInfo.localAddress(): String? {
        val all = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) hostAddresses else listOfNotNull(host)
        return all.filterIsInstance<Inet4Address>().mapNotNull { it.hostAddress }.firstOrNull { PcAddress.parse(it) != null }
    }
}
