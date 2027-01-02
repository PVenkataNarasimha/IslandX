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
import android.content.IntentFilter
import android.content.BroadcastReceiver
import android.os.BatteryManager
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import android.widget.Toast
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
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

    /** Files go on their own thread: a long one would hold up the pings, and the PC would seem gone. */
    private val files = Executors.newSingleThreadExecutor()

    /** Files the PC said "file-stop" to while the phone was sending them. */
    private val stopped = ConcurrentHashMap.newKeySet<String>()
    private val wake = LinkedBlockingQueue<Unit>(1)
    @Volatile private var screenOn = true
    private var screenWatch: BroadcastReceiver? = null
    private var networks: ConnectivityManager.NetworkCallback? = null

    @Volatile private var connection: PcLink.Connection? = null
    @Volatile private var running = false

    /** Whether the PC keeps notes and copies the same here; null while it isn't linked. */
    val syncs: Boolean?
        get() = connection?.let { it.notes != null }

    /** The text the PC sent last: sending it back from the phone is pointless. */
    private var fromPc: String? = null

    override fun onBind(intent: Intent?): IBinder? = null

    /** The battery as the PC heard it last: sent again only when it changes. */
    @Volatile private var battery: Pair<Int, Boolean>? = null
    private var batteryWatch: BroadcastReceiver? = null

    override fun onCreate() {
        super.onCreate()
        current = this
        store = Store(this)
        island = Island(this)
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(CHANNEL, "Link with the PC", NotificationManager.IMPORTANCE_LOW).apply { setShowBadge(false) },
        )
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(FILES_CHANNEL, "Files from the PC", NotificationManager.IMPORTANCE_DEFAULT),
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
        if (intent?.action == ACTION_SEND_FILES) {
            val clip = intent.clipData
            sendFiles(if (clip == null) emptyList() else List(clip.itemCount) { clip.getItemAt(it).uri }.filterNotNull())
        }
        if (!running) {
            running = true
            watchNetworks()
            batteryWatch = object : BroadcastReceiver() {
                override fun onReceive(context: Context, intent: Intent) = sendBattery(intent)
            }.also { registerReceiver(it, IntentFilter(Intent.ACTION_BATTERY_CHANGED)) }
            watchScreen()
            thread(name = "IslandX link") { keepLinked() }
        } else {
            tryNow() // The app was opened: its user waits for the link.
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

    /** Not linked: tries at once, not when the wait is over. */
    private fun tryNow() {
        if (connection == null) wake.offer(Unit)
    }

    /** While the screen is off nobody sees the island's clock, and looking for the PC can wait. */
    private fun watchScreen() {
        screenOn = getSystemService(PowerManager::class.java).isInteractive
        screenWatch = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                screenOn = intent.action == Intent.ACTION_SCREEN_ON
                island.setAwake(screenOn)
                if (screenOn) tryNow()
            }
        }.also {
            registerReceiver(it, IntentFilter(Intent.ACTION_SCREEN_ON).apply { addAction(Intent.ACTION_SCREEN_OFF) })
        }
        island.setAwake(screenOn)
    }

    /**
     * The longest wait between two tries. Each keeps the Wi-Fi busy for seconds, so away from home, or with the
     * screen off, they are rare; a new network, the screen or the app being opened end the wait.
     */
    private fun longestWait(): Long {
        val connectivity = getSystemService(ConnectivityManager::class.java)
        val now = connectivity.getNetworkCapabilities(connectivity.activeNetwork)
        val local = now != null && (now.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || now.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))
        return if (local && screenOn) 60_000L else 300_000L
    }

    /** Connects, reads until the PC goes, and tries again: sooner after a network change, slower while it isn't there. */
    private fun keepLinked() {
        var wait: Long
        var pause = 2_000L // Doubles with each try that finds nothing.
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
                battery = null
                onMain { sendBattery(registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))) }
                pause = 2_000L
                wait = pause
                tryLast = true
                val notes = Notes.of(this)
                c.notes?.let {
                    notes.linked(it)
                    send(c, listOf(Msg("sync")))
                }
                onMain {
                    island.setColors(c.colors)
                    island.setConnected(true)
                    island.say("Linked with your PC")
                    update("Linked with ${c.pcName}")
                }
                val pings = sender.scheduleWithFixedDelay({ quietly { c.send(Msg("ping")) } }, PcLink.PING_MS, PcLink.PING_MS, TimeUnit.MILLISECONDS)
                val inbox = Files.Inbox(this)
                try {
                    while (running) {
                        val message = c.read() ?: break
                        val text = message.text
                        when (message.t) {
                            "clip" -> if (!text.isNullOrEmpty()) onMain { fromPc(c.pcName, text) }
                            "notes" -> message.items?.let {
                                send(c, notes.listed(it, message.id))
                                if (notes.keptBoth()) onMain { island.say("A note changed on both · Both kept", 4) }
                            }
                            "note" -> notes.arrived(message)
                            "copies" -> send(c, Copies.listed(message.items))
                            "copy" -> Copies.arrived(message)
                            "file", "file-part", "file-end" -> inbox.take(message) { name, size ->
                                onMain { island.say("From PC · $name · ${size(size)}", 4) }
                            }?.let { arrived(c, message.id, it) }
                            "file-stop" -> {
                                message.id?.let { stopped.add(it) }
                                inbox.take(message) { _, _ -> }?.let { arrived(c, null, it) }
                            }
                        }
                    }
                } finally {
                    inbox.close()
                    pings.cancel(false)
                    connection = null
                    notes.unlinked()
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
                if (tryLast) pause = minOf(pause * 2, longestWait())
                wait = if (tryLast) pause else 500L
            }
            if (running && wake.poll(wait, TimeUnit.MILLISECONDS) != null) {
                pause = 2_000L
                tryLast = true
            }
        }
    }

    /** From the sender's thread: the one that reads must go on reading, or both ends could wait for each other. */
    private fun send(c: PcLink.Connection, messages: List<Msg>) {
        if (messages.isNotEmpty()) sender.execute { quietly { messages.forEach { c.send(it) } } }
    }

    /** Notes were changed on the phone: to the PC now, or when it is linked again. */
    fun sendNotes() {
        connection?.let { send(it, Notes.of(this).toSend()) }
    }

    /** A copy was pinned, unpinned or deleted on the phone. False when the PC isn't linked. */
    fun changeCopy(message: Msg): Boolean {
        send(connection ?: return false, listOf(message))
        return true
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

    /** A file from the PC arrived: a notification that opens it; or it didn't, and the PC hears why. */
    private fun arrived(c: PcLink.Connection, id: String?, a: Files.Inbox.Arrival) {
        if (a.uri == null) {
            if (id != null) quietly { c.send(Msg("file-stop", id = id, text = "Not saved on the phone: ${a.problem}.")) }
            onMain { island.say("${a.name} didn't arrive: ${a.problem}", 4) }
            return
        }
        onMain {
            island.say("From PC · ${a.name}", 4)
            val view = Intent(Intent.ACTION_VIEW).setDataAndType(a.uri, a.mime ?: "*/*")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            val open = PendingIntent.getActivity(this, a.uri.hashCode(), view, PendingIntent.FLAG_IMMUTABLE)
            getSystemService(NotificationManager::class.java).notify(
                a.uri.hashCode(),
                Notification.Builder(this, FILES_CHANNEL)
                    .setSmallIcon(R.drawable.ic_island)
                    .setContentTitle("From your PC")
                    .setContentText(a.name)
                    .setContentIntent(open)
                    // On its own: joined with the link's notification, a tap would open IslandX and not the file.
                    .setGroup(a.uri.toString())
                    .setAutoCancel(true)
                    .build(),
            )
        }
    }

    /** Sends shared or picked files to the PC, one after another, with how far it got on the island. */
    private fun sendFiles(uris: List<Uri>) {
        if (uris.isEmpty()) return island.say("Nothing to send")
        if (connection == null) return island.say("Not linked with your PC")
        files.execute {
            var sent = 0
            for ((i, uri) in uris.withIndex()) {
                val c = connection ?: break
                // The app that has the file answers this, and may fail in any way.
                val (name, size) = try {
                    Files.describe(contentResolver, uri)
                } catch (e: Exception) {
                    null
                } ?: ("file" to -1L)
                val count = if (uris.size > 1) " (${i + 1} of ${uris.size})" else ""
                try {
                    // A size the app doesn't say is found by reading it once.
                    val length = if (size >= 0) size else contentResolver.openInputStream(uri)?.let { Files.length(it) } ?: 0L
                    val input = contentResolver.openInputStream(uri) ?: throw IOException("It can't be read.")
                    var shown = -1.0
                    Files.send(c, input, Files.safeName(name), length, contentResolver.getType(uri), { stopped.remove(it) }) { p ->
                        if (p - shown >= 0.05 || p >= 1.0) {
                            shown = p
                            onMain { island.say("To PC · $name$count · ${(p * 100).toInt()}%", 30) }
                        }
                    }
                    sent++
                } catch (e: Exception) {
                    onMain { island.say("$name didn't go: ${e.message ?: "the PC went"}", 4) }
                    if (connection == null) break
                }
            }
            if (sent > 0) onMain { island.say(if (sent == 1) "Sent to PC" else "Sent $sent files to PC") }
        }
    }

    /** The battery, when its percent or charging changed; the PC says when it runs low. */
    private fun sendBattery(intent: Intent?) {
        intent ?: return
        val level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100)
        if (level < 0 || scale <= 0) return
        val now = (level * 100 / scale) to (intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0)
        val c = connection ?: return
        if (now == battery) return
        battery = now
        sender.execute { quietly { c.send(Msg("battery", level = now.first, charging = now.second)) } }
    }

    /** A notification from another app (NoticeListener), to the PC's island. */
    fun notice(app: String, text: String) {
        val c = connection ?: return
        sender.execute { quietly { c.send(Msg("notice", name = app, text = text.take(Link.MAX_TEXT))) } }
    }

    /** A new network: the PC may be there, so try at once. */
    private fun watchNetworks() {
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                tryNow()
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
        current = null
        batteryWatch?.let { unregisterReceiver(it) }
        screenWatch?.let { unregisterReceiver(it) }
        running = false
        wake.offer(Unit)
        connection?.close()
        networks?.let { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(it) }
        sender.shutdownNow()
        files.shutdownNow()
        island.hide()
        super.onDestroy()
    }

    companion object {
        const val ACTION_SEND = "io.github.islandx.phone.SEND"
        /** The running service, for NoticeListener; null when it isn't. */
        @Volatile var current: LinkService? = null
            private set

        const val ACTION_SEND_FILES = "io.github.islandx.phone.SEND_FILES"
        const val EXTRA_TEXT = "text"
        private const val CHANNEL = "link"
        private const val FILES_CHANNEL = "files"
        private const val NOTIFICATION = 1

        fun size(bytes: Long): String = when {
            bytes < 1 shl 20 -> "${maxOf(1, bytes shr 10)} KB"
            bytes < 1 shl 30 -> String.format(java.util.Locale.ROOT, "%.1f MB", bytes / 1048576.0)
            else -> String.format(java.util.Locale.ROOT, "%.2f GB", bytes / 1073741824.0)
        }

        /**
         * Sends files (shared or picked) through the link; the service may read them as long as it runs. An app can
         * share a file without letting this one read it: Android then refuses to pass it on, and the user hears so.
         */
        fun sendFiles(context: Context, uris: List<Uri>) {
            if (uris.isEmpty()) return
            val clip = ClipData.newRawUri("files", uris[0]).apply { uris.drop(1).forEach { addItem(ClipData.Item(it)) } }
            val intent = Intent(context, LinkService::class.java).setAction(ACTION_SEND_FILES).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            intent.clipData = clip
            try {
                context.startForegroundService(intent)
            } catch (e: SecurityException) {
                Toast.makeText(context, "That app doesn't let IslandX read the file", Toast.LENGTH_LONG).show()
            }
        }

        fun preview(text: String): String = text.replace(Regex("\\s+"), " ").trim().let { if (it.length > 40) it.take(39) + "…" else it }

        /** Starts the link (or sends [text] through it) when a PC is paired. */
        fun start(context: Context, text: String? = null) {
            val intent = Intent(context, LinkService::class.java)
            if (text != null) intent.setAction(ACTION_SEND).putExtra(EXTRA_TEXT, text.take(Link.MAX_TEXT))
            context.startForegroundService(intent)
        }
    }
}
