package io.github.islandx.phone

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import java.io.IOException
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * Keeps the phone linked with the paired PC: finds it (where it was last, else by mDNS), connects, and
 * connects again when the network changes. What the PC copies lands on the phone's clipboard at once; what is
 * sent from the phone (a tap on the island, Share, the Quick Settings tile) goes to the PC. A foreground
 * service, with its notification, as Android wants for something that stays connected.
 */
class LinkService : Service() {
    private lateinit var store: Store
    private lateinit var island: Island
    private val main = Handler(Looper.getMainLooper())
    private val sender = Executors.newSingleThreadScheduledExecutor()
    private val wake = LinkedBlockingQueue<Unit>()
    private var networks: ConnectivityManager.NetworkCallback? = null

    @Volatile private var connection: PcLink.Connection? = null
    @Volatile private var running = false

    /** The text the PC sent last: sending it back from the phone is pointless. */
    private var fromPc: String? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        store = Store(this)
        island = Island(this)
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "Link with the PC", NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) },
        )
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val pc = store.pc
        goForeground(notification(if (connection != null) "Linked with ${pc?.name}" else "Looking for ${pc?.name ?: "your PC"}…"))
        if (pc == null) {
            stopSelf()
            return START_NOT_STICKY
        }
        island.setColors(store.colors)
        if (store.islandOn) island.show() else island.hide()
        if (intent?.action == ACTION_SEND) {
            send(intent.getStringExtra(EXTRA_TEXT))
        }
        if (!running) {
            running = true
            watchNetworks()
            thread(name = "IslandX link") { keepLinked() }
        }
        return START_STICKY
    }

    private fun goForeground(notification: Notification) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(NOTIFICATION, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        } else {
            startForeground(NOTIFICATION, notification)
        }
    }

    /** Connects, reads until the PC goes, and tries again: sooner after a network change, slower while it isn't there. */
    private fun keepLinked() {
        var wait = 2_000L
        var tryLast = true
        while (running) {
            val pc = store.pc ?: break
            try {
                val (host, port) = where(pc, tryLast) ?: throw IOException("${pc.name} isn't on this network.")
                val c = PcLink(store.phoneId, store.phoneName).connect(host, port, pc)
                store.host = host
                store.port = port
                c.colors?.let { store.colors = it }
                connection = c
                wait = 2_000L
                tryLast = true
                onMain {
                    island.setColors(c.colors)
                    island.setConnected(true)
                    island.say("Linked with your PC")
                    update("Linked with ${c.pcName}")
                }
                val pings = sender.scheduleWithFixedDelay({ quietly { c.send(Msg("ping")) } }, PcLink.PING_MS, PcLink.PING_MS, TimeUnit.MILLISECONDS)
                try {
                    while (running) {
                        val message = c.read() ?: break
                        val text = message.text
                        if (message.t == "clip" && !text.isNullOrEmpty()) onMain { fromPc(c.pcName, text) }
                    }
                } finally {
                    pings.cancel(false)
                    connection = null
                    c.close()
                }
                onMain {
                    island.setConnected(false)
                    update("Looking for ${pc.name}…")
                }
            } catch (e: NotPaired) {
                onMain {
                    island.say("Your PC forgot this phone · Pair again", 6)
                    update("${pc.name} doesn't know this phone any more: pair again")
                }
                wait = 60_000L
            } catch (e: Exception) {
                // Not there, gone, or something else answered: try where it was last and the network in turn.
                tryLast = !tryLast
                wait = if (tryLast) minOf(wait * 2, 30_000L) else 500L
            }
            if (running) wake.poll(wait, TimeUnit.MILLISECONDS)
        }
    }

    /** Where it answered last, or where mDNS finds it now. */
    private fun where(pc: PairedPc, tryLast: Boolean): Pair<String, Int>? {
        val last = store.host
        if (tryLast && last != null) return last to store.port
        return Finder(this).find(8_000) { it.id == pc.id }.firstOrNull { it.id == pc.id }?.let { it.host to it.port }
    }

    /** On the island the PC is just "PC": its full name ("charan-HP-Pavilion-…") would leave no room for the text. */
    private fun fromPc(name: String, text: String) {
        fromPc = text
        getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("From $name", text))
        island.say("From PC · ${preview(text)}", 4)
    }

    /** Sends what was copied on the phone, and says how it went on the island. */
    private fun send(text: String?) {
        val c = connection
        when {
            text.isNullOrEmpty() -> island.say("Nothing copied")
            text == fromPc -> island.say("That came from your PC")
            c == null -> island.say("Not linked with your PC")
            else -> sender.execute {
                try {
                    c.send(Msg("clip", text = text.take(Link.MAX_TEXT)))
                    onMain { island.say("Sent to PC · ${preview(text)}") }
                } catch (e: IOException) {
                    onMain { island.say("Not sent: the PC went") }
                }
            }
        }
    }

    /** A new network: the PC may be there, so try at once. */
    private fun watchNetworks() {
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                wake.offer(Unit)
            }
        }
        getSystemService(ConnectivityManager::class.java).registerDefaultNetworkCallback(callback)
        networks = callback
    }

    private fun notification(text: String): Notification {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val sendNow = PendingIntent.getActivity(
            this, 1, Intent(this, SendClipActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE,
        )
        return Notification.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_island)
            .setContentTitle("IslandX")
            .setContentText(text)
            .setContentIntent(open)
            .setOngoing(true)
            .addAction(Notification.Action.Builder(null, "Send what's copied", sendNow).build())
            .build()
    }

    private fun update(text: String) = getSystemService(NotificationManager::class.java).notify(NOTIFICATION, notification(text))

    private fun onMain(action: () -> Unit) {
        main.post(action)
    }

    private fun quietly(action: () -> Unit) {
        try {
            action()
        } catch (e: IOException) {
            // The reader notices too.
        }
    }

    override fun onDestroy() {
        running = false
        wake.offer(Unit)
        connection?.close()
        networks?.let { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(it) }
        sender.shutdownNow()
        island.hide()
        super.onDestroy()
    }

    companion object {
        const val ACTION_SEND = "io.github.islandx.phone.SEND"
        const val EXTRA_TEXT = "text"
        private const val CHANNEL = "link"
        private const val NOTIFICATION = 1

        fun preview(text: String): String = text.replace(Regex("\\s+"), " ").trim().let { if (it.length > 40) it.take(39) + "…" else it }

        /** Starts the link (or sends [text] through it) when a PC is paired. */
        fun start(context: Context, text: String? = null) {
            val intent = Intent(context, LinkService::class.java)
            if (text != null) intent.setAction(ACTION_SEND).putExtra(EXTRA_TEXT, text)
            context.startForegroundService(intent)
        }
    }
}
