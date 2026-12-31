package io.github.islandx.phone

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.fail
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File

/**
 * The phone's code against the PC's own: runs only when a PC test host listens (ISLANDX_TEST_PORT), which
 * pairs every phone, writes the code it shows to ISLANDX_TEST_CODE_FILE, and sends every copy back as "echo: …".
 * It keeps notes and copies the same too, and starts with a note as long as they get, another one, and one copy.
 */
class PcLinkTest {
    @Test
    fun pairsWithThePc_thenCopiesGoBothWays() {
        val port = System.getenv("ISLANDX_TEST_PORT")?.toIntOrNull()
        assumeTrue("No PC test host", port != null)
        val link = PcLink("kotlin-phone", "Kotlin phone")
        var shown: String? = null
        val pc = link.pair("127.0.0.1", port!!) { _, code ->
            shown = code
            true
        }
        assertNotNull(pc)
        assertEquals(File(System.getenv("ISLANDX_TEST_CODE_FILE")!!).readText().trim(), shown)

        link.connect("127.0.0.1", port, pc!!).use { connection ->
            assertEquals("Test PC", connection.pcName)
            assertEquals(listOf("#000000", "#FFFFFF", "#7FE0C8"), connection.colors)
            connection.send(Msg("clip", text = "from the phone ✓ ünïcode 😀"))
            val back = connection.read()
            assertEquals("clip", back?.t)
            assertEquals("echo: from the phone ✓ ünïcode 😀", back?.text)
            connection.send(Msg("ping"))
            assertEquals("pong", connection.read()?.t)
        }

        link.connect("127.0.0.1", port, pc).use { connection ->
            val file = File.createTempFile("notes", ".json").also { it.delete() }
            val notes = Notes(file)
            notes.linked(connection.notes!!)
            notes.write(null, "from the phone ✓\n[ ] ünïcode 😀")
            connection.send(Msg("sync"))
            Copies.forget()
            var lists = 0
            // The first list, and the PC's answer to the new note; the two notes; the copies and their text.
            while (lists < 2 || notes.all.size < 3 || Copies.all?.size != 1) {
                val message = connection.read()!!
                when (message.t) {
                    "notes" -> notes.listed(message.items!!, message.id).forEach { connection.send(it) }.also { lists++ }
                    "note" -> notes.arrived(message)
                    "copies" -> Copies.listed(message.items).forEach { connection.send(it) }
                    "copy" -> Copies.arrived(message)
                }
            }
            assertEquals(Notes.MAX_LENGTH, notes.find("long")!!.text.length)
            assertEquals("from the PC ✓ 😀\nline", notes.find("pc")!!.text)
            assertEquals("copied on the PC 😀", Copies.all!!.single().text)
            assertEquals(3, notes.all.count { !it.changed }) // The fingerprints agree, on the PC and here.
            file.delete()
        }

        try {
            PcLink("stranger", "Stranger").connect("127.0.0.1", port, pc)
            fail("A phone the PC doesn't know got in.")
        } catch (e: NotPaired) {
            // As it should.
        }
        try {
            PcLink("kotlin-phone", "Kotlin phone").connect("127.0.0.1", port, PairedPc(pc.id, pc.name, ByteArray(32)))
            fail("The wrong key got in.")
        } catch (e: java.io.IOException) {
            // The PC's "ready" doesn't open with the wrong key.
        }
    }
}
