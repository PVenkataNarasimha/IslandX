package io.github.islandx.phone

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.net.wifi.WifiManager
import java.util.concurrent.CountDownLatch
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

/**
 * IslandX PCs on this network, by mDNS: each announces "_islandx._tcp" with its id. Blocking: not on the main
 * thread. Android resolves one service at a time, so they are resolved in turn.
 */
class Finder(context: Context) {
    data class Found(val name: String, val id: String?, val host: String, val port: Int)

    private val nsd = context.getSystemService(NsdManager::class.java)
    private val wifi = context.applicationContext.getSystemService(WifiManager::class.java)

    /** Looks for up to [timeoutMs]; stops early once [enough] says so. */
    fun find(timeoutMs: Long, enough: (Found) -> Boolean = { false }): List<Found> {
        val seen = LinkedBlockingQueue<NsdServiceInfo>()
        val listener = object : NsdManager.DiscoveryListener {
            override fun onServiceFound(info: NsdServiceInfo) {
                seen.offer(info)
            }

            override fun onServiceLost(info: NsdServiceInfo) {}
            override fun onDiscoveryStarted(type: String) {}
            override fun onDiscoveryStopped(type: String) {}
            override fun onStartDiscoveryFailed(type: String, code: Int) {}
            override fun onStopDiscoveryFailed(type: String, code: Int) {}
        }
        // Some phones drop multicast while the screen is off unless an app holds this.
        val multicast = wifi?.createMulticastLock("islandx")?.apply {
            setReferenceCounted(false)
            acquire()
        }
        val found = mutableListOf<Found>()
        try {
            nsd.discoverServices(Link.SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, listener)
            val end = System.currentTimeMillis() + timeoutMs
            while (true) {
                val left = end - System.currentTimeMillis()
                if (left <= 0) break
                val info = seen.poll(left, TimeUnit.MILLISECONDS) ?: break
                val resolved = resolve(info, minOf(left, 5_000)) ?: continue
                if (found.none { it.host == resolved.host && it.port == resolved.port }) {
                    found += resolved
                    if (enough(resolved)) break
                }
            }
        } finally {
            try {
                nsd.stopServiceDiscovery(listener)
            } catch (e: IllegalArgumentException) {
                // It never started.
            }
            multicast?.release()
        }
        return found
    }

    @Suppress("DEPRECATION") // resolveService and host: the newer ways need Android 14.
    private fun resolve(info: NsdServiceInfo, timeoutMs: Long): Found? {
        var result: Found? = null
        val done = CountDownLatch(1)
        nsd.resolveService(info, object : NsdManager.ResolveListener {
            override fun onResolveFailed(info: NsdServiceInfo, code: Int) = done.countDown()

            override fun onServiceResolved(info: NsdServiceInfo) {
                val host = info.host?.hostAddress
                if (host != null) {
                    result = Found(info.serviceName, info.attributes["id"]?.let { String(it, Charsets.UTF_8) }, host, info.port)
                }
                done.countDown()
            }
        })
        done.await(timeoutMs, TimeUnit.MILLISECONDS)
        return result
    }
}
