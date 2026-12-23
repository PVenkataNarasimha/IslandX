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
