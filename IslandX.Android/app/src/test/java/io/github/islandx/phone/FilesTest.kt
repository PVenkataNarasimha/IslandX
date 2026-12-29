package io.github.islandx.phone

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test

class FilesTest {
    @Test
    fun aFilePart_RoundTrips_AsThePcWritesIt() {
        // As System.Text.Json writes LinkMessage: Data as base64, Size as a number.
        val pc = """{"t":"file","id":"f1","name":"photo.jpg","size":5000000000,"mime":"image/jpeg"}""".toByteArray()
        val file = Msg.decode(pc)!!
        assertEquals(listOf("file", "f1", "photo.jpg", "image/jpeg"), listOf(file.t, file.id, file.name, file.mime))
        assertEquals(5_000_000_000L, file.size)
        val part = Msg.decode(Msg("file-part", id = "f1", data = byteArrayOf(1, 2, 3)).encode())!!
        assertArrayEquals(byteArrayOf(1, 2, 3), part.data)
    }

    @Test
    fun safeName_KeepsOnlyAName_AsThePcDoes() {
        assertEquals("passwd", Files.safeName("../../etc/passwd"))
        assertEquals("b.pdf", Files.safeName("C:\\Users\\a\\b.pdf"))
        assertEquals("bashrc", Files.safeName(".bashrc"))
        assertEquals("a_b_.txt", Files.safeName("a:b?.txt"))
        assertEquals("file", Files.safeName(null))
    }

    @Test
    fun safeName_FitsAFileSystem_InAnyScript() {
        val name = Files.safeName("క".repeat(150) + ".jpg")
        assertEquals("క".repeat(78) + ".jpg", name)
        assertEquals("a".repeat(116) + ".jpg", Files.safeName("a".repeat(150) + ".jpg"))
    }

    @Test
    fun length_CountsToTheEnd() = assertEquals(200_000L, Files.length(java.io.ByteArrayInputStream(ByteArray(200_000))))
}
