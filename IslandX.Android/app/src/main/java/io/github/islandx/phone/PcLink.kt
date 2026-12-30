package io.github.islandx.phone

import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.util.Base64

/** The PC the phone is paired with: its id, its name, and the key the two keep. */
class PairedPc(val id: String, val name: String, val key: ByteArray)

/** The PC said no, with why ("Click Pair a phone…"). */
class PairRefused(why: String) : IOException(why)

/** The PC doesn't know this phone (any more): it was forgotten there. */
class NotPaired : IOException("The PC doesn't know this phone any more. Pair again.")

/**
 * The phone's end of the link (see Link): pairing with a PC, and sealed connections to the paired one.
 * Plain Kotlin on sockets, so the tests run it against the PC's own code. Calls block: not on the main thread.
 */
class PcLink(private val phoneId: String, private val phoneName: String) {

    /**
     * Pairs with the PC at [host]. [confirm] shows the code (which the PC shows too) and answers whether the user
     * says they match; it may block until then. Null when either side said no; throws when the PC refused or went.
     */
    fun pair(host: String, port: Int, confirm: (pcName: String, code: String) -> Boolean): PairedPc? {
        open(host, port).use { socket ->
            val input = socket.getInputStream()
            val out = socket.getOutputStream()
            val key = Link.newKey()
            val phoneKey = Link.publicKey(key)
            val nonce = Link.nonce()
            send(out, Msg("pair", id = phoneId, name = phoneName, commit = base64(Link.commitment(phoneKey, nonce))))
            val pc = read(input) ?: throw IOException("The PC closed the connection.")
            if (pc.t == "pair-no") throw PairRefused(pc.text ?: "The PC said no.")
            if (pc.t != "pair-key" || pc.id == null || pc.key == null || pc.nonce == null) throw IOException("The PC answered something else.")
            send(out, Msg("pair-open", key = base64(phoneKey), nonce = base64(nonce)))
            val pcKey = unbase64(pc.key)
            val (paired, code) = Link.pair(Link.agree(key, pcKey), phoneKey, pcKey, nonce, unbase64(pc.nonce))
            socket.soTimeout = ANSWER_MS // Both people take their time to compare.
            val yes = confirm(pc.name ?: "PC", code)
            send(out, Msg(if (yes) "pair-ok" else "pair-no"))
            val answer = read(input)
            return if (yes && answer?.t == "pair-ok") PairedPc(pc.id, pc.name ?: "PC", paired) else null
        }
    }

    /** A sealed connection to the paired PC, ready for copies. Throws when it can't be made. */
    fun connect(host: String, port: Int, pc: PairedPc): Connection {
        val socket = open(host, port)
        try {
            val input = socket.getInputStream()
            val out = socket.getOutputStream()
            val key = Link.newKey()
            val phoneKey = Link.publicKey(key)
            val nonce = Link.nonce()
            send(out, Msg("hello", id = phoneId, name = phoneName, key = base64(phoneKey), nonce = base64(nonce)))
            val hello = read(input) ?: throw IOException("The PC closed the connection.")
            if (hello.t == "unknown") throw NotPaired()
            if (hello.t != "hello" || hello.id != pc.id || hello.key == null || hello.nonce == null) throw IOException("That is another PC.")
            val pcKey = unbase64(hello.key)
            val (toPc, toPhone) = Link.sessionKeys(pc.key, Link.agree(key, pcKey), phoneKey, pcKey, nonce, unbase64(hello.nonce))
            val connection = Connection(socket, LinkCipher(toPc), LinkCipher(toPhone))
            val ready = connection.read() ?: throw IOException("The PC closed the connection.")
            if (ready.t != "ready") throw IOException("The PC answered something else.")
            connection.send(Msg("ready", name = phoneName))
            connection.pcName = ready.name ?: pc.name
            connection.colors = ready.colors
            connection.notes = ready.notes
            socket.soTimeout = IDLE_MS // A ping goes every PING_MS; no pong for this long means the PC is gone.
            return connection
        } catch (e: Exception) {
            socket.close()
            throw e
        }
    }

    /** One sealed connection: [send] from any thread, [read] on one. */
    class Connection internal constructor(private val socket: Socket, private val seal: LinkCipher, private val open: LinkCipher) : Closeable {
        private val out = socket.getOutputStream()
        private val input = socket.getInputStream()

        var pcName: String = "PC"
            internal set
        var colors: List<String>? = null
            internal set

        /** The id of the PC's notes; null when it doesn't keep notes and copies the same here (an older IslandX, or turned off). */
        var notes: String? = null
            internal set

        fun send(message: Msg) = synchronized(out) { Link.writeFrame(out, seal.seal(message.encode())) }

        /** The next message; null when the PC closed the connection. A frame that doesn't open ends it. */
        fun read(): Msg? {
            val frame = Link.readFrame(input) ?: return null
            val plain = open.open(frame) ?: throw IOException("A frame from the PC didn't open.")
            return Msg.decode(plain)
        }

        override fun close() = socket.close()
    }

    companion object {
        const val PING_MS = 30_000L
        private const val CONNECT_MS = 5_000
        private const val STEP_MS = 15_000
        private const val ANSWER_MS = 130_000
        private const val IDLE_MS = 75_000

        private fun open(host: String, port: Int) = Socket().apply {
            tcpNoDelay = true
            try {
                connect(InetSocketAddress(host, port), CONNECT_MS)
                soTimeout = STEP_MS
            } catch (e: IOException) {
                close()
                throw e
            }
        }

        private fun send(out: OutputStream, message: Msg) = Link.writeFrame(out, message.encode())

        private fun read(input: InputStream): Msg? = Link.readFrame(input)?.let { Msg.decode(it) }

        fun base64(bytes: ByteArray): String = Base64.getEncoder().encodeToString(bytes)

        fun unbase64(text: String): ByteArray = Base64.getDecoder().decode(text)
    }
}
