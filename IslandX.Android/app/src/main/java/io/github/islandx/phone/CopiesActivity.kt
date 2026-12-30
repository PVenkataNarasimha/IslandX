package io.github.islandx.phone

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.os.Bundle

/** The texts in the PC's clipboard history (see Copies): a tap copies one here, holding it pins or deletes it on both. */
@SuppressLint("SetTextI18n")
class CopiesActivity : PageActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        showPage()
    }

    override fun onResume() {
        super.onResume()
        if (Store(this).pc != null) LinkService.start(this)
        Copies.onChange = { main.post { list() } }
        list()
    }

    override fun onPause() {
        super.onPause()
        Copies.onChange = null
    }

    private fun list() {
        if (isDestroyed) return
        page.removeAllViews()
        text("Copied texts", 28f, bold = true)
        note(linkState("These are the ones it had last."))
        button("Send what's copied on this phone") {
            LinkService.start(this, clipboard().primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString() ?: "")
        }
        val all = Copies.all
        when {
            !Copies.isKnown -> note("What was copied shows here once the PC is linked.")
            all == null -> note("The PC keeps no clipboard history. Turn it on there: Settings > Clipboard history. What you copy still goes over at once.")
            all.isEmpty() -> note("Nothing copied yet.")
            else -> {
                note("Tap one to copy it on this phone; hold it for more.")
                for (c in all) {
                    row(c.text.trim().take(300), listOfNotNull(if (c.pinned) "Pinned" else null, ago(c.at)).joinToString(" · "), 3, { copy(c) }, { more(c) })
                }
            }
        }
    }

    private fun clipboard() = getSystemService(ClipboardManager::class.java)

    private fun copy(c: Copy) {
        clipboard().setPrimaryClip(ClipData.newPlainText("Copied text", c.text))
        toast("Copied")
    }

    private fun more(c: Copy) {
        AlertDialog.Builder(this)
            .setItems(arrayOf("Copy", if (c.pinned) "Unpin" else "Pin", "Delete")) { _, which ->
                val service = LinkService.current
                val done = when (which) {
                    1 -> service?.changeCopy(Msg("copy-pin", id = c.id, pinned = !c.pinned))
                    2 -> service?.changeCopy(Msg("copy-del", id = c.id))
                    else -> {
                        copy(c)
                        true
                    }
                }
                if (done != true) toast("The PC isn't linked now.")
            }
            .show()
    }
}
