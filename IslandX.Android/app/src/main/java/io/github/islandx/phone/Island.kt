package io.github.islandx.phone

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.text.SpannableString
import android.text.Spanned
import android.text.TextUtils
import android.text.format.DateFormat
import android.text.style.ForegroundColorSpan
import android.view.Gravity
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.TextView
import java.util.Date

/**
 * The island on the phone: a pill just under the status bar (as the PC's hangs under GNOME's top bar), in the
 * PC's colours. It shows the time and a dot, lit while the PC is linked; for a moment, what came from the PC or
 * went to it. A tap sends what is copied on the phone; a long press opens the app. Use it on the main thread.
 */
class Island(private val context: Context) {
    private val windows = context.getSystemService(WindowManager::class.java)
    private val handler = Handler(Looper.getMainLooper())
    private val density = context.resources.displayMetrics.density
    private var view: TextView? = null
    private var background = Color.BLACK
    private var text = Color.WHITE
    private var accent = Color.parseColor("#7FE0C8")
    private var connected = false
    private var messageUntil = 0L
    private var awake = true
    private val tick = object : Runnable {
        override fun run() {
            refresh()
            if (awake) handler.postDelayed(this, 60_000 - System.currentTimeMillis() % 60_000 + 50) // Right on the minute.
        }
    }

    /** False without the permission to show over other apps: the app asks for it. */
    fun show(): Boolean {
        if (view != null) return true
        if (!Settings.canDrawOverlays(context)) return false
        val pill = TextView(context).apply {
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            gravity = Gravity.CENTER
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            minWidth = dp(112)
            maxWidth = (context.resources.displayMetrics.widthPixels * 0.82).toInt()
            setPadding(dp(18), dp(7), dp(18), dp(7))
            elevation = dp(4).toFloat()
            setOnClickListener {
                // Android lets an app read the clipboard only while it is in front: a see-through screen, for an instant.
                context.startActivity(Intent(context, SendClipActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_NO_ANIMATION))
            }
            setOnLongClickListener {
                context.startActivity(Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                true
            }
        }
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT,
        ).apply {
            gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
            y = statusBarHeight() + dp(4)
        }
        windows.addView(pill, params)
        view = pill
        paint()
        tick.run()
        return true
    }

    fun hide() {
        handler.removeCallbacksAndMessages(null)
        view?.let { windows.removeView(it) }
        view = null
    }

    /** Its clock stands still while the screen is off. */
    fun setAwake(on: Boolean) {
        awake = on
        handler.removeCallbacks(tick)
        if (on && view != null) tick.run()
    }

    /** The PC's colours: background, text, accent. */
    fun setColors(colors: List<String>?) {
        if (colors?.size == 3) {
            try {
                background = Color.parseColor(colors[0])
                text = Color.parseColor(colors[1])
                accent = Color.parseColor(colors[2])
            } catch (e: IllegalArgumentException) {
                return // Not colours: the ones it has stay.
            }
            paint()
        }
    }

    fun setConnected(on: Boolean) {
        connected = on
        refresh()
    }

    /** A message for a few seconds, then the time again. */
    fun say(message: String, seconds: Int = 3) {
        val pill = view ?: return
        messageUntil = System.currentTimeMillis() + seconds * 1000L
        pill.text = message
        pill.animate().scaleX(1.06f).scaleY(1.06f).setDuration(110).withEndAction {
            pill.animate().scaleX(1f).scaleY(1f).setDuration(170).start()
        }.start()
        handler.postDelayed({ refresh() }, seconds * 1000L + 20)
    }

    private fun refresh() {
        val pill = view ?: return
        if (System.currentTimeMillis() < messageUntil) return
        val time = DateFormat.getTimeFormat(context).format(Date())
        val line = SpannableString("$time  ●")
        line.setSpan(ForegroundColorSpan(if (connected) accent else Color.GRAY), line.length - 1, line.length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
        pill.text = line
    }

    private fun paint() {
        val pill = view ?: return
        pill.setTextColor(text)
        pill.background = GradientDrawable().apply {
            cornerRadius = dp(20).toFloat()
            setColor(background)
        }
        refresh()
    }

    private fun statusBarHeight(): Int =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            windows.currentWindowMetrics.windowInsets.getInsets(WindowInsets.Type.statusBars()).top
        } else {
            olderStatusBarHeight()
        }

    /** Before Android 11 the system's own size is the only way to know. */
    @SuppressLint("InternalInsetResource", "DiscouragedApi")
    private fun olderStatusBarHeight(): Int {
        val id = context.resources.getIdentifier("status_bar_height", "dimen", "android")
        return if (id > 0) context.resources.getDimensionPixelSize(id) else dp(24)
    }

    private fun dp(value: Int) = (value * density).toInt()

    companion object {
        /** Whether it shows while the app is used: with a PC, switched on, and allowed over other apps. */
        fun isWanted(context: Context): Boolean {
            val store = Store(context)
            return store.pc != null && store.islandOn && Settings.canDrawOverlays(context)
        }
    }
}
