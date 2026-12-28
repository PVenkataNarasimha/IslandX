package io.github.islandx.phone

import android.content.Context
import android.os.Build
import android.provider.Settings
import java.util.UUID

/** What the app keeps, in its own private storage: this phone's id, the paired PC and where it was last. */
class Store(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("link", Context.MODE_PRIVATE)
    private val resolver = context.applicationContext.contentResolver

    /** Made once: the PC knows this phone by it. */
    val phoneId: String
        get() = prefs.getString("phoneId", null) ?: UUID.randomUUID().toString().also { prefs.edit().putString("phoneId", it).apply() }

    /** "Galaxy A80": the name set in the phone's settings, else its model. */
    val phoneName: String
        get() = Settings.Global.getString(resolver, "device_name")?.takeIf { it.isNotBlank() } ?: Build.MODEL

    var pc: PairedPc?
        get() {
            val id = prefs.getString("pcId", null) ?: return null
            val key = prefs.getString("pcKey", null) ?: return null
            return PairedPc(id, prefs.getString("pcName", null) ?: "PC", PcLink.unbase64(key))
        }
        set(value) {
            prefs.edit().apply {
                if (value == null) {
                    remove("pcId").remove("pcName").remove("pcKey").remove("host").remove("port").remove("colors")
                } else {
                    putString("pcId", value.id).putString("pcName", value.name).putString("pcKey", PcLink.base64(value.key))
                }
            }.apply()
        }

    /** Where the PC answered last; tried first, before looking for it on the network. */
    var host: String?
        get() = prefs.getString("host", null)
        set(value) = prefs.edit().putString("host", value).apply()

    var port: Int
        get() = prefs.getInt("port", Link.PORT)
        set(value) = prefs.edit().putInt("port", value).apply()

    /** The PC's island colours: background, text, accent. */
    var colors: List<String>?
        get() = prefs.getString("colors", null)?.split(',')?.takeIf { it.size == 3 }
        set(value) = prefs.edit().putString("colors", value?.takeIf { it.size == 3 }?.joinToString(",")).apply()

    var islandOn: Boolean
        get() = prefs.getBoolean("islandOn", true)
        set(value) = prefs.edit().putBoolean("islandOn", value).apply()
}
