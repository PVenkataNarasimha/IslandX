package io.github.islandx.phone

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CopiesTest {
    @Test
    fun onlyMissingTextsAreAskedFor_andThePcsOrderIsKept() {
        Copies.forget()
        assertFalse(Copies.isKnown)
        assertEquals(listOf(Msg("copy-get", ids = listOf("a", "b"))), Copies.listed(listOf(SyncItem("a"), SyncItem("b", pinned = true, at = 5))))
        Copies.arrived(Msg("copy", id = "b", text = "B"))
        Copies.arrived(Msg("copy", id = "gone", text = "?"))
        assertEquals(listOf(Copy("b", "B", true, 5)), Copies.all)
        Copies.arrived(Msg("copy", id = "a", text = "A"))
        assertEquals(emptyList<Msg>(), Copies.listed(listOf(SyncItem("b"), SyncItem("a"))))
        assertEquals(listOf("B", "A"), Copies.all!!.map { it.text })
        assertEquals(emptyList<Msg>(), Copies.listed(null)) // The PC's history was turned off.
        assertNull(Copies.all)
        assertTrue(Copies.isKnown)
        Copies.forget()
    }
}
