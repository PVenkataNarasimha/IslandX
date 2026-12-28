package io.github.islandx.phone

import android.app.Activity
import android.content.ClipboardManager

/**
 * A see-through screen, there for an instant: Android (10 and later) lets an app read the clipboard only while
 * it is in front, so a tap on the island, the tile or the notification brings this forward to read it and send it.
 */
class SendClipActivity : Activity() {
    private var sent = false

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (!hasFocus || sent) return
        sent = true
        val clip = getSystemService(ClipboardManager::class.java).primaryClip
        val text = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString()
        LinkService.start(this, text ?: "")
        finish()
        @Suppress("DEPRECATION") // The newer way needs Android 14.
        overridePendingTransition(0, 0)
    }
}
