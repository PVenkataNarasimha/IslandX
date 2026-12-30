package io.github.islandx.phone

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import kotlin.random.Random

/** The phone's notes against a stand-in for the PC that does what PhoneSync in IslandX.Core does. */
class NotesTest {
    @get:Rule val folder = TemporaryFolder()

    private val file by lazy { File(folder.root, "notes.json") }

    private class Pc(val id: String = "pc-notes") {
        class Item(var text: String, var pinned: Boolean = false)

        val notes = linkedMapOf<String, Item>()

        fun list(answered: String? = null) = Msg("notes", id = answered, items = notes.map { SyncItem(it.key, hash(it.value)) })

        fun hash(n: Item) = Notes.hash(n.text, n.pinned)

        fun take(m: Msg): List<Msg> {
            val id = m.id
            val note = notes[id]
            when (m.t) {
                "note-get" -> return m.ids!!.mapNotNull { i -> notes[i]?.let { Msg("note", id = i, text = it.text, pinned = it.pinned, at = 5) } }
                "note-put" -> when {
                    note == null -> if (notes.size < Notes.MAX_NOTES) notes[id!!] = Item(m.text!!, m.pinned!!)
                    hash(note) in m.ids!! -> {
                        note.text = m.text!!
                        note.pinned = m.pinned!!
                    }
                }
                "note-del" -> if (note != null && hash(note) in m.ids!!) notes.remove(id)
                else -> error(m.t)
            }
            return listOf(list(id))
        }
    }

    /** The link: what each side sent and the other hasn't read yet, in its order. */
    private class Wire(val pc: Pc, val phone: Notes) {
        val toPc = ArrayDeque<Msg>()
        val toPhone = ArrayDeque<Msg>()

        init {
            phone.linked(pc.id)
            toPhone += pc.list()
        }

        fun pcReads() {
            toPhone += pc.take(over(toPc.removeFirst()))
        }

        fun phoneReads() {
            val m = over(toPhone.removeFirst())
            if (m.t == "note") phone.arrived(m) else toPc += phone.listed(m.items!!, m.id)
        }

        /** Until both have nothing more to say. */
        fun settle() {
            toPc += phone.toSend()
            var steps = 0
            while (toPc.isNotEmpty() || toPhone.isNotEmpty()) {
                if (toPc.isNotEmpty()) pcReads() else phoneReads()
                assertTrue("They never finish.", ++steps < 5_000)
            }
        }

        private fun over(m: Msg) = Msg.decode(m.encode())!!
    }

    private fun texts(notes: Notes) = notes.all.map { it.text }.sorted()

    private fun texts(pc: Pc) = pc.notes.values.map { it.text }.sorted()

    @Test
    fun hash_asThePcWorksItOut() {
        assertEquals("LZ3kYkYC7kFbBCBuVzT1W3LRtfIBmlBVUYS374wRDeE=", Notes.hash("Milk ✓ ünï 😀\r\neggs"))
        assertFalse(Notes.hash("a") == Notes.hash("a", pinned = true))
    }

    @Test
    fun whatIsWrittenOnOne_isOnTheOther() {
        val pc = Pc()
        pc.notes["a"] = Pc.Item("from the PC")
        val phone = Notes(file)
        phone.write(null, "from the phone")
        val wire = Wire(pc, phone)
        wire.settle()
        assertEquals(listOf("from the PC", "from the phone"), texts(phone))
        assertEquals(texts(pc), texts(phone))

        phone.write("a", "from the PC, and the phone", pinned = true)
        wire.settle()
        assertEquals("from the PC, and the phone", pc.notes["a"]!!.text)
        assertTrue(pc.notes["a"]!!.pinned)

        phone.delete("a")
        wire.settle()
        assertEquals(listOf("from the phone"), texts(pc))
        pc.notes.clear()
        wire.toPhone += pc.list()
        wire.settle()
        assertEquals(emptyList<String>(), texts(phone))
    }

    @Test
    fun changesWhileThePcIsOff_goOverLater_alsoAfterTheAppWasClosed() {
        val pc = Pc()
        listOf("a", "b", "c", "d").forEach { pc.notes[it] = Pc.Item(it) }
        Notes(file).let {
            Wire(pc, it).settle()
            it.unlinked()
            it.write("a", "a on the phone")
            it.delete("b")
            it.delete("c")
            it.write(null, "new")
        }
        pc.notes["c"]!!.text = "c on the PC" // Changed there: more than the deletion here.
        pc.notes.remove("d")
        val phone = Notes(file)
        assertEquals(listOf("a on the phone", "d", "new"), texts(phone))
        Wire(pc, phone).settle()
        assertEquals(listOf("a on the phone", "c on the PC", "new"), texts(phone))
        assertEquals(texts(pc), texts(phone))
        assertFalse(phone.keptBoth())
    }

    @Test
    fun changedOnBoth_isKeptTwice_andTheOpenOneGoesOn() {
        val pc = Pc()
        pc.notes["a"] = Pc.Item("a")
        val phone = Notes(file)
        Wire(pc, phone).settle()
        phone.unlinked()
        phone.open = "a"
        phone.writeOpen("phone's", false)
        pc.notes["a"]!!.text = "PC's"
        Wire(pc, phone).settle()
        assertEquals(listOf("PC's", "phone's"), texts(phone))
        assertEquals(texts(pc), texts(phone))
        assertEquals("PC's", pc.notes["a"]!!.text)
        assertTrue(phone.keptBoth())
        assertFalse(phone.keptBoth())
        assertEquals("phone's", phone.find(phone.open!!)!!.text) // The editor goes on with its own text…
        assertEquals("PC's", phone.find("a")!!.text) // …and the PC's is a note of its own.
    }

    @Test
    fun aLostAnswer_isntAClash() {
        val pc = Pc()
        pc.notes["a"] = Pc.Item("a")
        val phone = Notes(file)
        val wire = Wire(pc, phone)
        wire.settle()
        phone.write("a", "ab")
        wire.toPc += phone.toSend()
        wire.pcReads() // The PC has it; the link goes before the phone hears so.
        phone.unlinked()
        phone.write("a", "abc")
        Wire(pc, Notes(file)).settle()
        assertEquals(listOf("abc"), texts(pc))
    }

    @Test
    fun takenBackWhileOnItsWay_staysTakenBack() {
        val pc = Pc()
        pc.notes["a"] = Pc.Item("a")
        val phone = Notes(file)
        val wire = Wire(pc, phone)
        wire.settle()
        phone.write("a", "ab")
        wire.toPc += phone.toSend()
        phone.write("a", "a")
        wire.settle()
        assertEquals(listOf("a"), texts(pc))
        assertEquals(listOf("a"), texts(phone))
    }

    @Test
    fun otherNotesOnThePc_getThesesAdded_andTheSameOnesAreNotDoubled() {
        val phone = Notes(file)
        val old = Pc()
        old.notes["a"] = Pc.Item("in both")
        old.notes["b"] = Pc.Item("only here")
        Wire(old, phone).settle()
        phone.unlinked()
        phone.open = "a"
        // The PC's file was lost, or it is a new PC: nothing here was deleted there.
        val new = Pc("other-notes")
        new.notes["z"] = Pc.Item("in both")
        Wire(new, phone).settle()
        assertEquals(listOf("in both", "only here"), texts(phone))
        assertEquals(texts(new), texts(phone))
        assertEquals("in both", phone.find(phone.open!!)!!.text)
        assertEquals("z", phone.open)
    }

    @Test
    fun whenThePcIsFull_theRestWaitsHere() {
        val pc = Pc()
        repeat(Notes.MAX_NOTES - 1) { pc.notes["$it"] = Pc.Item("$it") }
        val phone = Notes(file)
        phone.write(null, "one more")
        phone.write(null, "and one more")
        val wire = Wire(pc, phone)
        wire.settle()
        assertEquals(Notes.MAX_NOTES, pc.notes.size)
        assertEquals(Notes.MAX_NOTES + 1, phone.all.size)
        pc.notes.remove("7")
        wire.toPhone += pc.list()
        wire.settle()
        assertEquals(texts(pc), texts(phone))
    }

    @Test
    fun emptyNotesOnThePc_dontShow_andADamagedFileIsPutAside() {
        val pc = Pc()
        pc.notes["a"] = Pc.Item("  ")
        file.writeText("not json")
        val phone = Notes(file)
        assertTrue(File(file.path + ".damaged").exists())
        Wire(pc, phone).settle()
        assertEquals(emptyList<Note>(), phone.all)
        assertNull(phone.find("b"))
    }

    /** Both write, pin and delete at random, with the link slow or gone in between: in the end both have the same, and no text is lost. */
    @Test
    fun whateverHappens_bothEndUpTheSame() {
        repeat(1000) { seed ->
            val random = Random(seed)
            val file = File(folder.root, "random$seed.json")
            val pc = Pc()
            var phone = Notes(file)
            var wire: Wire? = null
            var n = 0
            // Every text written, and never knowingly replaced or deleted by someone who saw it.
            val alive = mutableSetOf<String>()
            repeat(60) {
                when (random.nextInt(10)) {
                    0 -> phone.write(null, "phone ${n++}").let { alive += it.text }
                    1, 2 -> phone.all.randomOrNull(random)?.let {
                        alive -= it.text
                        alive += phone.write(it.id, "phone ${n++}", random.nextBoolean()).text
                    }
                    3 -> phone.all.randomOrNull(random)?.let {
                        alive -= it.text
                        phone.delete(it.id)
                    }
                    4 -> {
                        pc.notes["pc$n"] = Pc.Item("pc $n").also { alive += it.text }
                        n++
                        wire?.toPhone?.add(pc.list())
                    }
                    5 -> pc.notes.values.randomOrNull(random)?.let {
                        alive -= it.text
                        it.text = "pc ${n++}"
                        alive += it.text
                        wire?.toPhone?.add(pc.list())
                    }
                    6 -> pc.notes.keys.randomOrNull(random)?.let {
                        alive -= pc.notes.remove(it)!!.text
                        wire?.toPhone?.add(pc.list())
                    }
                    7 -> if (wire == null) wire = Wire(pc, phone) else if (random.nextInt(3) == 0) {
                        phone.unlinked()
                        wire = null
                        if (random.nextBoolean()) phone = Notes(file)
                    }
                    else -> wire?.let { w ->
                        w.toPc += phone.toSend()
                        repeat(random.nextInt(4)) {
                            if (w.toPc.isNotEmpty() && random.nextBoolean()) w.pcReads() else if (w.toPhone.isNotEmpty()) w.phoneReads()
                        }
                    }
                }
            }
            phone.unlinked()
            Wire(pc, phone).settle()
            assertEquals("seed $seed", texts(pc), texts(phone))
            assertEquals("seed $seed", pc.notes.map { it.key to pc.hash(it.value) }.toSet(), phone.all.map { it.id to it.hash }.toSet())
            assertTrue("seed $seed lost ${alive - texts(pc).toSet()}", texts(pc).containsAll(alive))
        }
    }

    @Test
    fun checklists_asOnThePc() {
        assertEquals("a\n[ ] b\nc", Notes.toggleTask("a\nb\nc", 2))
        assertEquals("a\n  [x] b", Notes.toggleTask("a\n  [ ] b", 5))
        assertEquals("[ ] a", Notes.toggleTask("[X] a", 0))
        assertEquals("Shopping" to "1/2 done", Notes.summary("\n# Shopping\n[ ] milk\n- [x] eggs"))
        assertEquals("Empty note" to null, Notes.summary(" "))
    }
}
