package io.github.islandx.phone

import android.content.ContentResolver
import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest
import java.util.UUID

/**
 * Files with the PC, both ways, as IslandX.Core/PhoneFiles.cs has them: "file" (id, name, size, type), then
 * "file-part"s of [PART_SIZE] bytes, then "file-end" with the SHA-256 of the whole; "file-stop" ends one early.
 * What arrives goes where the phone's apps look: photos to Pictures/IslandX, videos to Movies/IslandX, the rest
 * to Download/IslandX. It is hidden from them (pending) until the size and the hash match.
 */
object Files {
    const val PART_SIZE = 192 * 1024
    const val MAX_SIZE = 8L shl 30

    /** File systems take 255 bytes, and a letter of many scripts is three: this leaves room for " (2)". */
    private const val MAX_NAME_BYTES = 240

    /** Sends [input] (closed after) as [name]; [stopped] says the PC refused it; [progress] gets 0 to 1. */
    fun send(
        c: PcLink.Connection, input: InputStream, name: String, size: Long, mime: String?,
        stopped: (String) -> Boolean, progress: (Double) -> Unit,
    ) {
        val id = UUID.randomUUID().toString().replace("-", "")
        input.use {
            c.send(Msg("file", id = id, name = name, size = size, mime = mime))
            val sha = MessageDigest.getInstance("SHA-256")
            val buffer = ByteArray(PART_SIZE)
            var sent = 0L
            while (true) {
                val read = readFully(it, buffer)
                if (read <= 0) break
                if (stopped(id)) throw IOException("The PC stopped it.")
                sha.update(buffer, 0, read)
                c.send(Msg("file-part", id = id, data = buffer.copyOf(read)))
                sent += read
                progress(if (size > 0) sent.toDouble() / size else 1.0)
            }
            if (sent != size) {
                c.send(Msg("file-stop", id = id, text = "It changed on the phone while it was sent."))
                throw IOException("It changed while it was sent.")
            }
            c.send(Msg("file-end", id = id, hash = PcLink.base64(sha.digest())))
        }
    }

    private fun readFully(input: InputStream, buffer: ByteArray): Int {
        var total = 0
        while (total < buffer.size) {
            val n = input.read(buffer, total, buffer.size - total)
            if (n < 0) break
            total += n
        }
        return total
    }

    /** A shared file's name and size, as its app says. */
    fun describe(resolver: ContentResolver, uri: Uri): Pair<String, Long>? =
        resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { row ->
            if (!row.moveToFirst()) return null
            val name = row.getString(0)?.takeIf { it.isNotBlank() } ?: "file"
            val size = if (row.isNull(1)) -1L else row.getLong(1)
            name to size
        }

    /** As the PC does (PhoneFiles.SafeName): no folders, no hidden file, nothing a file system refuses. */
    fun safeName(name: String?): String {
        val n = (name ?: "").replace('\\', '/').substringAfterLast('/')
            .map { if (it < ' ' || it in "/\\:*?\"<>|") '_' else it }.joinToString("").trim().trimStart('.')
        if (n.isEmpty()) return "file"
        val ext = n.substringAfterLast('.', "").let { if (it.isNotEmpty() && it.length < 10) ".$it" else "" }
        return shorten(n.dropLast(ext.length), 120 - ext.length, MAX_NAME_BYTES - ext.toByteArray().size) + ext
    }

    /** The start of [text] that fits, cut between whole characters. */
    private fun shorten(text: String, length: Int, bytes: Int): String {
        var end = 0
        var left = bytes
        while (end < text.length) {
            val next = end + Character.charCount(text.codePointAt(end))
            left -= text.substring(end, next).toByteArray().size
            if (left < 0 || next > length) break
            end = next
        }
        return text.substring(0, end)
    }

    /** How long [input] is, by reading it to its end (closed after): skipping can go past the end of a file. */
    fun length(input: InputStream): Long = input.use {
        val buffer = ByteArray(1 shl 16)
        var total = 0L
        while (true) {
            val n = it.read(buffer)
            if (n < 0) break
            total += n
        }
        total
    }

    /** The files arriving on one connection. One thread: the connection's reader. */
    class Inbox(private val context: Context) {
        private inner class Incoming(val name: String, val size: Long, val mime: String?, val uri: Uri, val out: OutputStream) {
            val sha: MessageDigest = MessageDigest.getInstance("SHA-256")
            var written = 0L
        }

        private val open = HashMap<String, Incoming>()

        /** A file arrived ([uri]), or didn't ([problem]). */
        class Arrival(val name: String, val mime: String?, val uri: Uri?, val problem: String?)

        /** Takes a file's message: an Arrival when it ended one; [started] when one begins. */
        fun take(m: Msg, started: (String, Long) -> Unit): Arrival? {
            val id = m.id?.takeIf { it.length <= 64 } ?: return null
            when (m.t) {
                "file" -> {
                    drop(id)
                    val name = safeName(m.name)
                    val size = m.size ?: -1
                    if (size < 0 || size > MAX_SIZE) return Arrival(name, m.mime, null, "too big")
                    return try {
                        val (uri, out) = create(name, m.mime)
                        open[id] = Incoming(name, size, m.mime, uri, out)
                        started(name, size)
                        null
                    } catch (e: Exception) {
                        Arrival(name, m.mime, null, e.message ?: "no room")
                    }
                }
                "file-part" -> {
                    val f = open[id] ?: return null
                    val data = m.data ?: return null
                    return try {
                        if (f.written + data.size > f.size) throw IOException("longer than it said")
                        f.sha.update(data)
                        f.out.write(data)
                        f.written += data.size
                        null
                    } catch (e: IOException) {
                        drop(id)
                        Arrival(f.name, f.mime, null, e.message)
                    }
                }
                "file-end" -> {
                    val f = open.remove(id) ?: return null
                    val whole = f.written == f.size && m.hash == PcLink.base64(f.sha.digest())
                    return try {
                        f.out.close()
                        if (!whole) throw IOException("it changed on the way")
                        publish(f.uri)
                        Arrival(f.name, f.mime, address(f.uri), null)
                    } catch (e: IOException) {
                        delete(f.uri)
                        Arrival(f.name, f.mime, null, e.message)
                    }
                }
                "file-stop" -> {
                    val f = open[id] ?: return null
                    drop(id)
                    return Arrival(f.name, f.mime, null, m.text ?: "stopped on the PC")
                }
            }
            return null
        }

        /** The connection ended: what was still arriving goes. */
        fun close() = open.keys.toList().forEach { drop(it) }

        private fun drop(id: String) {
            val f = open.remove(id) ?: return
            try {
                f.out.close()
            } catch (e: IOException) {
                // Deleted anyway.
            }
            delete(f.uri)
        }

        private fun create(name: String, mime: String?): Pair<Uri, OutputStream> {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                val (collection, folder) = when {
                    mime?.startsWith("image/") == true -> MediaStore.Images.Media.EXTERNAL_CONTENT_URI to Environment.DIRECTORY_PICTURES
                    mime?.startsWith("video/") == true -> MediaStore.Video.Media.EXTERNAL_CONTENT_URI to Environment.DIRECTORY_MOVIES
                    else -> MediaStore.Downloads.EXTERNAL_CONTENT_URI to Environment.DIRECTORY_DOWNLOADS
                }
                val values = ContentValues().apply {
                    put(MediaStore.MediaColumns.DISPLAY_NAME, name)
                    mime?.let { put(MediaStore.MediaColumns.MIME_TYPE, it) }
                    put(MediaStore.MediaColumns.RELATIVE_PATH, "$folder/IslandX")
                    put(MediaStore.MediaColumns.IS_PENDING, 1)
                }
                val uri = context.contentResolver.insert(collection, values) ?: throw IOException("no room")
                val out = context.contentResolver.openOutputStream(uri) ?: throw IOException("can't write")
                return uri to out.buffered(1 shl 16)
            }
            // Android 8 and 9
            val dir = ArrivedFiles.folder(context).apply { mkdirs() }
            var file = File(dir, name)
            var i = 2
            while (file.exists()) file = File(dir, "${name.substringBeforeLast('.')} ($i)${name.substringAfterLast('.', "").let { if (it.isEmpty()) "" else ".$it" }}").also { i++ }
            return Uri.fromFile(file) to file.outputStream().buffered(1 shl 16)
        }

        private fun publish(uri: Uri) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                context.contentResolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
            }
        }

        /** The address other apps can open it by. */
        private fun address(uri: Uri) = if (uri.scheme == "file") ArrivedFiles.address(context, File(uri.path!!)) else uri

        private fun delete(uri: Uri) {
            try {
                if (uri.scheme == "file") File(uri.path!!).delete() else context.contentResolver.delete(uri, null, null)
            } catch (e: Exception) {
                // Left pending: Android removes pending files after a week.
            }
        }
    }
}
