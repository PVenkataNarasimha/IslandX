package io.github.islandx.phone

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** The same inputs and results as IslandX.Tests/PhoneLinkTests.cs: the phone and the PC must agree to the byte. */
class LinkTest {
    private fun run(first: Int, count: Int) = ByteArray(count) { (first + it).toByte() }

    private val secret = run(0x01, 32)
    private val phoneKey = run(0x40, 65)
    private val pcKey = run(0x80, 65)
    private val phoneNonce = run(0xA0, 16)
    private val pcNonce = run(0xB0, 16)
    private val fresh = run(0xC0, 32)

    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02X".format(it) }

    @Test
    fun keys_asThePcWorksThemOut() {
        assertEquals("EB979064DF117DFD87ACC6EB41C73809834E8B7375169FB1C74A022186D309EC", hex(Link.commitment(phoneKey, phoneNonce)))
        val (key, code) = Link.pair(secret, phoneKey, pcKey, phoneNonce, pcNonce)
        assertEquals("6993965F9EC0A9E1460E35FE7F0C0C839E8BE218B0BC8A329D224648B672AD37", hex(key))
        assertEquals("871005", code)
        val (toPc, toPhone) = Link.sessionKeys(key, fresh, phoneKey, pcKey, phoneNonce, pcNonce)
        assertEquals("6DA342820C4ECF7769B08E1AD080A79A4267FDE966557F0D8CE355E26D299371", hex(toPc))
        assertEquals("C3109A5C6489AF6C5931155B861C9683D6076BC9C6A057959359D748D2C772D3", hex(toPhone))
        val seal = LinkCipher(toPc)
        val message = "{\"t\":\"clip\",\"text\":\"Hello\"}".toByteArray()
        assertEquals("8B6019BA9689305B3AAE9E48698D9C3FAD736CF3216A0EA90B46C4887DB693E0DA36C5365C9CF13914D5D8", hex(seal.seal(message)))
        assertEquals("5761F93AB885EEA12A0932476943C7D41EF6A9CE331FA555C4F886557C78FC084EF3CCA008006703D0915F", hex(seal.seal(message)))
    }

    @Test
    fun cipher_refusesChangedReplayedAndReorderedFrames() {
        val key = run(7, 32)
        val seal = LinkCipher(key)
        val first = seal.seal("one".toByteArray())
        val second = seal.seal("two".toByteArray())
        val open = LinkCipher(key)
        assertNull(open.open(second))
        assertArrayEquals("one".toByteArray(), open.open(first))
        assertNull(open.open(first))
        assertArrayEquals("two".toByteArray(), open.open(second))
        first[0] = (first[0].toInt() xor 1).toByte()
        assertNull(LinkCipher(key).open(first))
    }

    @Test
    fun agree_bothSidesGetTheSameSecret() {
        val a = Link.newKey()
        val b = Link.newKey()
        assertArrayEquals(Link.agree(a, Link.publicKey(b)), Link.agree(b, Link.publicKey(a)))
        assertEquals(65, Link.publicKey(a).size)
    }

    @Test(expected = java.security.GeneralSecurityException::class)
    fun agree_refusesAPointOffTheCurve() {
        Link.agree(Link.newKey(), run(0x04, 65))
    }

    @Test
    fun messages_asThePcWritesThem() {
        val m = Msg.decode("{\"t\":\"hello\",\"id\":\"a\",\"key\":\"b\",\"nonce\":\"c\",\"colors\":[\"#000000\"]}".toByteArray())
        assertEquals(Msg("hello", id = "a", key = "b", nonce = "c", colors = listOf("#000000")), m)
        assertEquals(m, Msg.decode(m!!.encode()))
        assertNull(Msg.decode("not json".toByteArray()))
        assertNull(Msg.decode("{}".toByteArray()))
    }
}
