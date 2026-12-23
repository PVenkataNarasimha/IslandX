package io.github.islandx.phone

import android.app.Activity
import android.content.Intent
import android.os.Bundle

/** Share > IslandX: the shared text goes to the PC. */
class ShareActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        LinkService.start(this, intent?.getStringExtra(Intent.EXTRA_TEXT) ?: "")
        finish()
    }
}
