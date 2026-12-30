package io.github.islandx.phone

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.Intent
import android.os.Bundle
import android.text.Editable
import android.text.InputFilter
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.inputmethod.InputMethodManager
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout

/**
 * The notes, the same as on the PC (see Notes): the list, and one note open to write in. What is written is kept a
 * moment after the last key and when the screen is left, and goes to the PC then, or when it is linked again.
 */
@SuppressLint("SetTextI18n")
class NotesActivity : PageActivity() {
    private lateinit var notes: Notes

    private var pinned = false
    private var editor: EditText? = null
    private var pin: Button? = null

    /** The text as it was last kept or shown: only what the user typed since is a change. */
    private var kept = ""
    private var filling = false
    private val keep = Runnable { keep() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        notes = Notes.of(this)
        when {
            savedInstanceState?.getBoolean(OPEN) == true -> open(savedInstanceState.getString(ID), type = false)
            savedInstanceState == null && intent.action == NEW -> open(null, type = true)
            else -> list()
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        keep()
        outState.putBoolean(OPEN, editor != null)
        outState.putString(ID, notes.open)
    }

    override fun onResume() {
        super.onResume()
        if (Store(this).pc != null) LinkService.start(this)
        notes.onChange = { main.post { refresh() } }
        refresh()
    }

    override fun onPause() {
        super.onPause()
        notes.onChange = null
        keep()
    }

    @Deprecated("The newer way needs Android 13.")
    override fun onBackPressed() {
        if (editor == null) {
            @Suppress("DEPRECATION")
            super.onBackPressed()
        } else {
            close()
        }
    }

    private fun refresh() {
        if (isDestroyed) return
        if (editor == null) list() else showOpen()
    }

    // The list

    private fun list() {
        showPageOnce()
        text("Notes", 28f, bold = true)
        note(linkState("What you write here goes there when it is."))
        button("New note") { if (notes.isFull) toast("There are ${Notes.MAX_NOTES} notes: delete one first.") else open(null, type = true) }
        val all = notes.all
        if (all.isEmpty()) note("No notes yet.")
        for (n in all) {
            val (title, done) = Notes.summary(n.text)
            val detail = listOfNotNull(if (n.pinned) "Pinned" else null, done, ago(n.at)).joinToString(" · ")
            row(title, detail, 1, { open(n.id, type = false) }, { delete(n.id) })
        }
    }

    /** The list stays where it was scrolled to when something in it changes. */
    private fun showPageOnce() {
        if (listShown) {
            page.removeAllViews()
        } else {
            showPage()
            listShown = true
        }
    }

    private var listShown = false

    // One note

    /** @param type with the keyboard, to write at once. */
    private fun open(note: String?, type: Boolean) {
        notes.open = note
        listShown = false
        val n = note?.let { notes.find(it) }
        pinned = n?.pinned == true
        val text = EditText(this).apply {
            background = null
            gravity = Gravity.TOP or Gravity.START
            hint = "Write something. A line like \"remind 3pm call Ravi\" reminds you on the PC."
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
            filters = arrayOf(InputFilter.LengthFilter(Notes.MAX_LENGTH))
            textSize = 17f
            isSaveEnabled = false // The note itself is kept.
            setPadding(dp(20), dp(8), dp(20), dp(16))
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
                override fun afterTextChanged(s: Editable?) {
                    if (filling) return
                    main.removeCallbacks(keep)
                    main.postDelayed(keep, KEEP_MS)
                }
            })
        }
        editor = text
        val bar = LinearLayout(this).apply {
            setPadding(dp(12), dp(8), dp(12), 0)
            fun add(label: String, click: () -> Unit) = Button(context, null, android.R.attr.borderlessButtonStyle).apply {
                this.text = label
                isAllCaps = false
                maxLines = 1
                setPadding(0, 0, 0, 0) // Five fit side by side on a small phone.
                setOnClickListener { click() }
            }.also { addView(it, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)) }
            add("Done") { close() }
            add("Tick") { tick() }
            pin = add("") {
                pinned = !pinned
                keep()
                showPin()
            }
            add("Share") { share() }
            add("Delete") { notes.open?.let { delete(it) } ?: close() }
        }
        show(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(bar)
            addView(text, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
        })
        fill(n?.text ?: "")
        showPin()
        if (type) {
            text.requestFocus()
            text.post { getSystemService(InputMethodManager::class.java).showSoftInput(text, 0) }
        }
    }

    private fun fill(text: String) {
        val e = editor ?: return
        val caret = e.selectionStart
        filling = true
        e.setText(text)
        filling = false
        e.setSelection(caret.coerceIn(0, e.length()))
        kept = text
    }

    private fun showPin() {
        pin?.text = if (pinned) "Unpin" else "Pin"
    }

    /** The open note may have changed on the PC. What is being typed here stays. */
    private fun showOpen() {
        val open = notes.open ?: return
        val n = notes.find(open)
        if (editor?.text.toString() != kept) return // Kept in a moment; on a true clash both stay.
        if (n == null) {
            toast("Deleted on the PC")
            closeQuietly()
            return
        }
        if (n.text != kept) fill(n.text)
        pinned = n.pinned
        showPin()
    }

    /** Keeps what is written, and sends it. A note without a word isn't one. */
    private fun keep() {
        main.removeCallbacks(keep)
        val text = editor?.text?.toString() ?: return
        val before = notes.open?.let { notes.find(it) }
        if (text.isBlank() || (text == kept && (before == null || before.pinned == pinned))) return
        notes.writeOpen(text, pinned)
        kept = text
        LinkService.current?.sendNotes()
    }

    private fun close() {
        keep()
        // All of it was taken out: that deletes it.
        if (editor?.text.isNullOrBlank()) notes.open?.let { notes.delete(it) }
        LinkService.current?.sendNotes()
        closeQuietly()
    }

    private fun closeQuietly() {
        main.removeCallbacks(keep)
        editor?.let { getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(it.windowToken, 0) }
        notes.open = null
        editor = null
        pin = null
        list()
    }

    /** The line the caret is on: a task, ticked or not. */
    private fun tick() {
        val e = editor ?: return
        val before = e.text.toString()
        val caret = e.selectionStart.coerceAtLeast(0)
        val after = Notes.toggleTask(before, caret)
        e.setText(after)
        e.setSelection((caret + after.length - before.length).coerceIn(0, e.length()))
    }

    private fun share() {
        val text = editor?.text?.toString().orEmpty()
        if (text.isBlank()) return
        startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text), null))
    }

    private fun delete(note: String) {
        AlertDialog.Builder(this)
            .setMessage("Delete this note, on the PC too?")
            .setPositiveButton("Delete") { _, _ ->
                main.removeCallbacks(keep)
                notes.delete(note)
                LinkService.current?.sendNotes()
                closeQuietly()
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private companion object {
        /** From the shortcut on the app's icon. */
        const val NEW = "io.github.islandx.phone.NEW_NOTE"
        const val OPEN = "open"
        const val ID = "id"
        const val KEEP_MS = 700L
    }
}
