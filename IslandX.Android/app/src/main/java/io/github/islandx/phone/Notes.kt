package io.github.islandx.phone

import android.content.Context
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.UUID

/**
 * A note. [known] are the fingerprints the PC may have it by: the one both agreed on last, then those sent since.
 * [changed] here, and the PC doesn't have that yet.
 */
data class Note(
    val id: String,
    val text: String,
    val pinned: Boolean = false,
    val at: Long = 0,
    val known: List<String> = emptyList(),
    val changed: Boolean = false,
) {
    val hash: String by lazy { Notes.hash(text, pinned) }
}

/**
 * The notes, the same as on the PC (see PhoneSync in IslandX.Core): kept here too, so they can be read and written
 * while the PC is off. After every change the PC sends a list of what it has; from that, this works out what to ask
 * for and what to send. A note that was changed on both is kept twice: nothing written is lost.
 * Safe from any thread. Plain Kotlin on a file, so the tests run it.
 */
class Notes(private val file: File) {
    private class Deleted(val id: String, val known: List<String>)

    /** The PC's notes these belong to. Other ones (another PC, or its file was lost) get these added, not taken for deleted. */
    private var pcNotes: String? = null
    private var notes = listOf<Note>()
    private var deleted = listOf<Deleted>()

    // While linked:

    /** What the PC has, by id; null until it said so. */
    private var pc: Map<String, String>? = null

    /** Notes whose change or deletion is on its way: one at a time each, so the PC's answer is about that one. */
    private val waiting = mutableSetOf<String>()

    /** Notes asked for, with the fingerprint they were asked for at. */
    private val asked = mutableMapOf<String, String>()

    /** The id of the note that is open to write in, if any: when that note gets another id, this does too. */
    @get:Synchronized @set:Synchronized
    var open: String? = null
    private var keptBoth = false

    /** Something changed that didn't come from the screen; called on any thread. */
    @Volatile var onChange: (() -> Unit)? = null

    init {
        load()
    }

    /** Pinned first, then the last changed; those left empty on the PC don't show. */
    val all: List<Note>
        @Synchronized get() = notes.filter { it.text.isNotBlank() }.sortedWith(compareByDescending<Note> { it.pinned }.thenByDescending { it.at })

    val isFull: Boolean
        @Synchronized get() = notes.size >= MAX_NOTES

    @Synchronized
    fun find(id: String): Note? = notes.find { it.id == id }

    /** Writes the [open] note, which may be a new one. */
    @Synchronized
    fun writeOpen(text: String, pinned: Boolean) {
        open = write(open, text, pinned).id
    }

    /** Writes a note: a new one, or the one with this [id]. */
    @Synchronized
    fun write(id: String?, text: String, pinned: Boolean = false, now: Long = System.currentTimeMillis()): Note {
        val clean = text.replace("\r\n", "\n").take(MAX_LENGTH)
        val before = id?.let { find(it) }
        if (before != null && before.text == clean && before.pinned == pinned) return before
        // Pinning isn't writing: the note keeps its time.
        val at = if (before != null && before.text == clean) before.at else now
        val note = Note(before?.id ?: newId(), clean, pinned, at, before?.known ?: emptyList(), changed = true)
        notes = if (before == null) listOf(note) + notes else notes.map { if (it.id == note.id) note else it }
        save()
        return note
    }

    @Synchronized
    fun delete(id: String) {
        val note = find(id) ?: return
        notes = notes - note
        // The PC may have it, or be getting it right now.
        if (note.known.isNotEmpty()) deleted = deleted + Deleted(note.id, note.known)
        save()
    }

    // The link

    /** The PC is linked, and its notes have this id. */
    @Synchronized
    fun linked(pcId: String) {
        unlinked()
        if (pcId == pcNotes) return
        pcNotes = pcId
        notes = notes.map { it.copy(known = emptyList(), changed = true) }
        deleted = emptyList()
        save()
    }

    @Synchronized
    fun unlinked() {
        pc = null
        waiting.clear()
        asked.clear()
    }

    /** The PC's list of notes: what to send it now. [answered]: the note whose change or deletion it answers. */
    fun listed(items: List<SyncItem>, answered: String?): List<Msg> {
        val out: List<Msg>
        synchronized(this) {
            pc = items.associate { it.id to (it.hash ?: "") }
            waiting.remove(answered)
            out = compare()
        }
        onChange?.invoke()
        return out
    }

    /** What was changed here since; nothing while the PC isn't linked. */
    @Synchronized
    fun toSend(): List<Msg> = compare()

    /** A note the PC sent. One that was changed or deleted here meanwhile stays so: the next list settles it. */
    fun arrived(message: Msg) {
        val id = message.id ?: return
        synchronized(this) {
            asked.remove(id)
            val mine = notes.find { it.id == id }
            if (mine?.changed == true || id in waiting || deleted.any { it.id == id } || pc?.containsKey(id) != true) return
            val new = Note(id, message.text ?: "", message.pinned == true, message.at ?: System.currentTimeMillis())
            val note = new.copy(known = listOf(new.hash))
            notes = if (mine == null) notes + note else notes.map { if (it.id == id) note else it }
            save()
        }
        onChange?.invoke()
    }

    /** True once after a note that was changed on both was kept twice. */
    @Synchronized
    fun keptBoth(): Boolean = keptBoth.also { keptBoth = false }

    private fun compare(): List<Msg> {
        val pc = pc ?: return emptyList()
        val out = mutableListOf<Msg>()
        val before = notes to deleted

        deleted = deleted.filter { gone ->
            val there = pc[gone.id]
            when {
                gone.id in waiting -> true
                there != null && there in gone.known -> {
                    waiting += gone.id
                    out += Msg("note-del", id = gone.id, ids = gone.known)
                    true
                }
                else -> false // Gone there too; or changed there since, and so it comes back.
            }
        }

        val get = mutableListOf<String>()
        fun ask(id: String, hash: String) {
            if (asked[id] != hash) {
                asked[id] = hash
                get += id
            }
        }

        var count = pc.size
        fun put(note: Note): Note {
            val sent = note.copy(known = (note.known - note.hash) + note.hash)
            waiting += note.id
            out += Msg("note-put", id = note.id, text = note.text, pinned = note.pinned, at = note.at, ids = sent.known)
            return sent
        }

        val mine = notes.map { it.id }.toMutableSet()
        notes = notes.mapNotNull { note ->
            val there = pc[note.id]
            when {
                note.id in waiting -> note
                there == note.hash -> if (note.changed || note.known != listOf(there)) note.copy(known = listOf(there), changed = false) else note
                !note.changed -> {
                    if (there != null) ask(note.id, there)
                    note.takeIf { there != null } // Not there any more: deleted on the PC.
                }
                there == null -> {
                    // The PC may have the very same under another id: after its file or this phone's was lost.
                    val twin = pc.entries.find { it.value == note.hash && it.key !in mine && deleted.none { d -> d.id == it.key } }?.key
                    when {
                        twin != null -> {
                            mine += twin
                            if (open == note.id) open = twin
                            note.copy(id = twin, known = listOf(note.hash), changed = false)
                        }
                        count < MAX_NOTES -> {
                            count++
                            put(note)
                        }
                        else -> note // As many as the PC keeps: it waits here.
                    }
                }
                there in note.known -> put(note.copy(known = note.known.drop(note.known.indexOf(there))))
                else -> {
                    // Changed on both: this one becomes a note of its own, and the PC's comes under the id they had.
                    val copy = note.copy(id = newId(), known = emptyList())
                    if (open == note.id) open = copy.id
                    mine -= note.id
                    mine += copy.id
                    keptBoth = true
                    if (count < MAX_NOTES) {
                        count++
                        put(copy)
                    } else {
                        copy
                    }
                }
            }
        }
        for ((id, hash) in pc) if (id !in mine && deleted.none { it.id == id }) ask(id, hash)
        if (get.isNotEmpty()) out += Msg("note-get", ids = get)
        if (before != notes to deleted) save()
        return out
    }

    // The file

    private fun load() {
        try {
            val o = JSONObject(file.readText())
            pcNotes = o.optString("pcNotes").ifEmpty { null }
            notes = o.getJSONArray("notes").objects().map {
                Note(it.getString("id"), it.getString("text"), it.optBoolean("pinned"), it.optLong("at"), it.optJSONArray("known").strings(), it.optBoolean("changed"))
            }
            deleted = o.getJSONArray("deleted").objects().map { Deleted(it.getString("id"), it.optJSONArray("known").strings()) }
        } catch (e: IOException) {
            // No notes yet.
        } catch (e: JSONException) {
            file.renameTo(File(file.path + ".damaged")) // The PC's come again.
        }
    }

    /** Whole or not at all: a phone that dies while writing keeps the notes as they were. */
    private fun save() {
        val o = JSONObject()
            .put("pcNotes", pcNotes ?: "")
            .put("notes", JSONArray(notes.map {
                JSONObject().put("id", it.id).put("text", it.text).put("pinned", it.pinned).put("at", it.at).put("known", JSONArray(it.known)).put("changed", it.changed)
            }))
            .put("deleted", JSONArray(deleted.map { JSONObject().put("id", it.id).put("known", JSONArray(it.known)) }))
        val new = File(file.path + ".new")
        try {
            new.outputStream().use {
                it.write(o.toString().toByteArray())
                it.fd.sync()
            }
            if (!new.renameTo(file)) { // Only Windows, where the tests run too, doesn't replace a file so.
                file.delete()
                new.renameTo(file)
            }
        } catch (e: IOException) {
            // The storage is full: they are still in memory, and written with the next change.
        }
    }

    private fun JSONArray.objects() = List(length()) { getJSONObject(it) }

    private fun JSONArray?.strings() = this?.let { a -> List(a.length()) { a.getString(it) } } ?: emptyList()

    companion object {
        /** As many, and as long, as on the PC (NotesFile). */
        const val MAX_NOTES = 200
        const val MAX_LENGTH = 100_000

        private var one: Notes? = null

        /** The phone's notes: one for the whole app. */
        @Synchronized
        fun of(context: Context): Notes = one ?: Notes(File(context.applicationContext.filesDir, "notes.json")).also { one = it }

        /** As PhoneSync.Hash on the PC. */
        fun hash(text: String, pinned: Boolean = false): String =
            PcLink.base64(MessageDigest.getInstance("SHA-256").digest(((if (pinned) "1" else "0") + text.replace("\r\n", "\n")).toByteArray()))

        private fun newId() = UUID.randomUUID().toString().replace("-", "")

        // Checklist lines, exactly as on the PC (NoteFormat, NoteSummary): "[ ] milk", "[x] milk".

        /** Ticks the line the caret is on, or unticks it; any other line becomes one to tick. */
        fun toggleTask(text: String, caret: Int): String {
            val start = if (caret == 0) 0 else text.lastIndexOf('\n', caret - 1) + 1
            val body = start + text.substring(start).takeWhile { it == ' ' || it == '\t' }.length
            val rest = text.substring(body)
            return text.substring(0, body) + when {
                rest.startsWith("[ ]") -> "[x]" + rest.drop(3)
                rest.startsWith("[x]", ignoreCase = true) -> "[ ]" + rest.drop(3)
                else -> "[ ] $rest"
            }
        }

        /** The first line that says something, without its marks; and "2/5 done" when there is a checklist. */
        fun summary(text: String): Pair<String, String?> {
            var title = ""
            var done = 0
            var total = 0
            for (raw in text.lineSequence()) {
                var line = raw.trim().trimStart('-', '*', '•', '#', ' ')
                val ticked = line.startsWith("[x]", ignoreCase = true)
                if (ticked || line.startsWith("[ ]")) {
                    total++
                    if (ticked) done++
                    line = line.drop(3).trim()
                }
                if (title.isEmpty()) title = line
            }
            return title.ifEmpty { "Empty note" } to if (total > 0) "$done/$total done" else null
        }
    }
}
