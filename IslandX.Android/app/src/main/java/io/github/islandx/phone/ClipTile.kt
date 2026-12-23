package io.github.islandx.phone

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.TileService

/** A Quick Settings tile: "Send to PC", for what is copied on the phone. */
class ClipTile : TileService() {
    override fun onClick() {
        val intent = Intent(this, SendClipActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE))
        } else {
            collapseTo(intent)
        }
    }

    /** Before Android 14 this is the only way: the newer one doesn't exist there. */
    @SuppressLint("StartActivityAndCollapseDeprecated")
    @Suppress("DEPRECATION")
    private fun collapseTo(intent: Intent) = startActivityAndCollapse(intent)
}
