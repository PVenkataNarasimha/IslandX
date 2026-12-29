package io.github.islandx.phone

import android.app.Notification
import android.content.ComponentName
import android.content.Context
import android.provider.Settings
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification

/**
 * The phone's notifications, to the PC's island, once the user allows it in Android's settings: the PC shows
 * them and copies a one-time code in one at once. Ongoing ones (music, downloads), summaries, and IslandX's own
 * stay on the phone; one that only updated with the same text isn't sent again.
 */
class NoticeListener : NotificationListenerService() {
    private val last = HashMap<String, String>()

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        val n = sbn.notification
        if (sbn.packageName == packageName || sbn.isOngoing || n.flags and Notification.FLAG_GROUP_SUMMARY != 0) return
        val extras = n.extras
        val title = extras.getCharSequence(Notification.EXTRA_TITLE)?.toString().orEmpty()
        val body = (extras.getCharSequence(Notification.EXTRA_BIG_TEXT) ?: extras.getCharSequence(Notification.EXTRA_TEXT))?.toString().orEmpty()
        val text = listOf(title, body).filter { it.isNotBlank() }.joinToString(": ")
        if (text.isBlank() || last[sbn.key] == text) return
        last[sbn.key] = text
        if (last.size > 200) last.clear()
        val app = try {
            packageManager.getApplicationLabel(packageManager.getApplicationInfo(sbn.packageName, 0)).toString()
        } catch (e: Exception) {
            sbn.packageName
        }
        LinkService.current?.notice(app, text)
    }

    override fun onNotificationRemoved(sbn: StatusBarNotification) {
        last.remove(sbn.key)
    }

    companion object {
        fun isAllowed(context: Context): Boolean =
            Settings.Secure.getString(context.contentResolver, "enabled_notification_listeners")
                ?.contains(ComponentName(context, NoticeListener::class.java).flattenToString()) == true
    }
}
