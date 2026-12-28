package io.github.islandx.phone

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.app.AlertDialog
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Typeface
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.provider.Settings
import android.text.InputType
import android.view.Gravity
import android.view.WindowInsets
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * The app's one screen, in English as the PC app is: what it needs (showing over other apps, notifications), pairing with the PC (found on
 * the network, or by its address), and once paired, the island's switch, sending now, and forgetting the PC.
 */
@SuppressLint("SetTextI18n")
class MainActivity : Activity() {
    private lateinit var store: Store
    private lateinit var page: LinearLayout
    private val main = Handler(Looper.getMainLooper())
    private var waiting: AlertDialog? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        store = Store(this)
        page = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(16), dp(20), dp(24))
        }
        val scroll = ScrollView(this).apply { addView(page) }
        // Android 15 draws apps under the system bars: the page keeps clear of them.
        scroll.setOnApplyWindowInsetsListener { view, insets ->
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                val bars = insets.getInsets(WindowInsets.Type.systemBars())
                view.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            } else {
                @Suppress("DEPRECATION")
                view.setPadding(insets.systemWindowInsetLeft, insets.systemWindowInsetTop, insets.systemWindowInsetRight, insets.systemWindowInsetBottom)
            }
            insets
        }
        setContentView(scroll)
    }

    override fun onResume() {
        super.onResume()
        if (store.pc != null) LinkService.start(this) // The island shows once it may.
        render()
    }

    private fun render() {
        page.removeAllViews()
        text("IslandX", 28f, bold = true)
        note("The island on your phone, linked with IslandX on your PC.")
        if (!Settings.canDrawOverlays(this)) {
            button("Allow the island over other apps") {
                startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
            }
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            button("Allow its notification") { requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1) }
        }
        val pc = store.pc
        if (pc == null) showPairing() else showLinked(pc)
    }

    // Not paired yet

    private fun showPairing() {
        heading("Pair with your PC")
        note("On the PC: IslandX Settings > Phone > Pair a phone. Then pick the PC here.")
        val found = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        page.addView(found)
        button("Look again") { look(found) }
        note("Not found? Type the address IslandX's settings show on the PC:")
        val address = EditText(this).apply {
            hint = "192.168.1.20:${Link.PORT}"
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
            setSingleLine()
        }
        page.addView(address)
        button("Pair") {
            val (host, port) = parse(address.text.toString()) ?: return@button toast("That isn't an address.")
            pair(host, port)
        }
        look(found)
    }

    private fun look(found: LinearLayout) {
        found.removeAllViews()
        found.addView(noteView("Looking on this network…"))
        thread {
            val pcs = Finder(this).find(6_000)
            main.post {
                found.removeAllViews()
                if (pcs.isEmpty()) found.addView(noteView("No PC found. Is IslandX's phone link on, on the same Wi-Fi?"))
                pcs.forEach { pc -> found.addView(buttonView("${pc.name} · ${pc.host}") { pair(pc.host, pc.port) }) }
            }
        }
    }

    private fun pair(host: String, port: Int) {
        waiting = AlertDialog.Builder(this).setMessage("Asking the PC…").setCancelable(false).show()
        thread {
            try {
                val pc = PcLink(store.phoneId, store.phoneName).pair(host, port) { name, code -> ask(name, code) }
                main.post {
                    waiting?.dismiss()
                    if (pc == null) {
                        toast("Not paired.")
                        return@post
                    }
                    store.pc = pc
                    store.host = host
                    store.port = port
                    LinkService.start(this)
                    toast("Paired with ${pc.name}.")
                    render()
                }
            } catch (e: Exception) {
                main.post {
                    waiting?.dismiss()
                    AlertDialog.Builder(this).setTitle("Not paired").setMessage(e.message ?: e.javaClass.simpleName).setPositiveButton("OK", null).show()
                }
            }
        }
    }

    /** On the link's thread: shows the code, and waits for the answer. */
    private fun ask(pcName: String, code: String): Boolean {
        val answer = LinkedBlockingQueue<Boolean>()
        main.post {
            waiting?.dismiss()
            val shown = TextView(this).apply {
                text = "${code.take(3)} ${code.drop(3)}"
                textSize = 36f
                typeface = Typeface.DEFAULT_BOLD
                gravity = Gravity.CENTER
                setPadding(0, dp(12), 0, dp(4))
            }
            AlertDialog.Builder(this)
                .setTitle("Pair with $pcName?")
                .setMessage("The PC shows a code too. Pair only if it is this one; a different code means another device may be listening in.")
                .setView(shown)
                .setPositiveButton("Pair") { _, _ ->
                    answer.offer(true)
                    waiting = AlertDialog.Builder(this).setMessage("Waiting for the PC…").setCancelable(false).show()
                }
                .setNegativeButton("Don't pair") { _, _ -> answer.offer(false) }
                .setOnCancelListener { answer.offer(false) }
                .show()
        }
        return answer.poll(2, TimeUnit.MINUTES) ?: false
    }

    // Paired

    private fun showLinked(pc: PairedPc) {
        heading("Linked with ${pc.name}")
        note("The dot on the island is lit while the PC is linked. IslandX keeps the link in the background.")
        page.addView(Switch(this).apply {
            text = "Show the island"
            textSize = 16f
            isChecked = store.islandOn
            setPadding(0, dp(12), 0, dp(12))
            setOnCheckedChangeListener { _, on ->
                store.islandOn = on
                LinkService.start(this@MainActivity)
            }
        })
        if (!getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName)) {
            note("Phones pause apps in the background to save battery, and the link with them. Leave IslandX out of that:")
            button("Keep the link on in the background") { keepRunning() }
        }
        button("Send photos, videos or files to the PC") {
            startActivityForResult(
                Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
                    .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true),
                PICK_FILES,
            )
        }
        if (!NoticeListener.isAllowed(this)) {
            note("See your phone's notifications on the PC's island, and have one-time codes (OTP) copied there at once:")
            button("Allow IslandX to read notifications") { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) }
        }
        note("Or Share > Send to PC from Gallery or any app. What the PC sends lands in Pictures, Movies or Download, in IslandX.")
        button("Send what's copied now") {
            val clip = getSystemService(ClipboardManager::class.java).primaryClip
            LinkService.start(this, clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString() ?: "")
        }
        note(
            "What you copy on the PC is on this phone's clipboard at once. To send from the phone: copy, then tap the island " +
                "(or Share > IslandX, or the IslandX tile in Quick Settings). Android lets apps read the clipboard only when you ask.",
        )
        button("Forget ${pc.name}") {
            AlertDialog.Builder(this)
                .setTitle("Forget ${pc.name}?")
                .setMessage("The link ends. To link again, pair again; forget this phone on the PC too (IslandX Settings > Phone).")
                .setPositiveButton("Forget") { _, _ ->
                    store.pc = null
                    stopService(Intent(this, LinkService::class.java))
                    render()
                }
                .setNegativeButton("Cancel", null)
                .show()
        }
    }

    @Deprecated("The newer way needs AndroidX, which this app doesn't use.")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION")
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != PICK_FILES || resultCode != RESULT_OK || data == null) return
        val clip = data.clipData
        val uris = if (clip != null) List(clip.itemCount) { clip.getItemAt(it).uri } else listOfNotNull(data.data)
        LinkService.sendFiles(this, uris)
    }

    /** Android's own dialog, which asks the user; the link is what a sync app needs it for. */
    @SuppressLint("BatteryLife")
    private fun keepRunning() {
        startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
    }

    // Small parts

    private fun parse(text: String): Pair<String, Int>? {
        val parts = text.trim().split(':')
        val host = parts[0].takeIf { it.isNotEmpty() } ?: return null
        val port = parts.getOrNull(1)?.toIntOrNull() ?: Link.PORT
        return if (parts.size <= 2 && port in 1..65535) host to port else null
    }

    private fun text(value: String, size: Float, bold: Boolean = false) = page.addView(TextView(this).apply {
        text = value
        textSize = size
        if (bold) typeface = Typeface.DEFAULT_BOLD
        setPadding(0, dp(8), 0, dp(4))
    })

    private fun heading(value: String) {
        text(value, 19f, bold = true)
        page.getChildAt(page.childCount - 1).setPadding(0, dp(24), 0, dp(4))
    }

    private fun note(value: String) = page.addView(noteView(value))

    private fun noteView(value: String) = TextView(this).apply {
        text = value
        textSize = 14f
        alpha = 0.75f
        setPadding(0, dp(4), 0, dp(8))
    }

    private fun button(label: String, click: () -> Unit) = page.addView(buttonView(label, click))

    private fun buttonView(label: String, click: () -> Unit) = Button(this).apply {
        text = label
        isAllCaps = false
        setOnClickListener { click() }
        layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { topMargin = dp(6) }
    }

    private fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_SHORT).show()

    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()

    private companion object {
        const val PICK_FILES = 2
    }
}
