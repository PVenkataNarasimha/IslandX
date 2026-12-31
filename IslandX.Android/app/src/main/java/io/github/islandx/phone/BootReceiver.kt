package io.github.islandx.phone

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** After the phone starts, or the app is updated: linked again, without opening the app. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action in listOf(Intent.ACTION_BOOT_COMPLETED, Intent.ACTION_MY_PACKAGE_REPLACED) && Store(context).pc != null) {
            try {
                LinkService.start(context)
            } catch (e: IllegalStateException) {
                // Android 15 says "started" again when an app that was force-stopped is opened, and doesn't
                // always let a service start from that. The app's screens start it as well.
            }
        }
    }
}
