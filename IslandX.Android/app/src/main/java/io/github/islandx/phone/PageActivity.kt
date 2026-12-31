package io.github.islandx.phone

import android.app.Activity
import android.graphics.Rect
import android.graphics.Typeface
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.TypedValue
import android.view.View
import android.view.WindowInsets
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast

/** What the app's screens have in common: a page that scrolls, and the few parts it is made of. */
abstract class PageActivity : Activity() {
    protected lateinit var page: LinearLayout
        private set
    protected val main = Handler(Looper.getMainLooper())
    private var shown: View? = null
    private var bars = Rect()

    override fun onResume() {
        super.onResume()
        makeRoom()
    }

    /** An empty page, to fill. */
    protected fun showPage() {
        page = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(16), dp(20), dp(24))
        }
        show(ScrollView(this).apply { addView(page) })
    }

    /** Android 15 draws apps under the system bars and the keyboard: the screen keeps clear of them. */
    protected fun show(view: View) {
        shown = view
        view.setOnApplyWindowInsetsListener { _, insets ->
            bars = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                val i = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime())
                Rect(i.left, i.top, i.right, i.bottom)
            } else {
                @Suppress("DEPRECATION")
                Rect(insets.systemWindowInsetLeft, insets.systemWindowInsetTop, insets.systemWindowInsetRight, insets.systemWindowInsetBottom)
            }
            makeRoom()
            insets
        }
        setContentView(view)
        makeRoom() // Before Android 15 the window itself keeps clear of the bars, and the view may never hear of them.
        view.requestApplyInsets()
    }

    /** Room for the bars, and for the island while it shows: it would cover a button. */
    protected fun makeRoom() {
        val island = if (Island.isWanted(this)) resources.getDimensionPixelSize(R.dimen.island_room) else 0
        shown?.setPadding(bars.left, bars.top + island, bars.right, bars.bottom)
    }

    protected fun text(value: String, size: Float, bold: Boolean = false) = page.addView(TextView(this).apply {
        text = value
        textSize = size
        if (bold) typeface = Typeface.DEFAULT_BOLD
        setPadding(0, dp(8), 0, dp(4))
    })

    protected fun heading(value: String) {
        text(value, 19f, bold = true)
        page.getChildAt(page.childCount - 1).setPadding(0, dp(24), 0, dp(4))
    }

    protected fun note(value: String) = page.addView(noteView(value))

    protected fun noteView(value: String) = TextView(this).apply {
        text = value
        textSize = 14f
        alpha = 0.75f
        setPadding(0, dp(4), 0, dp(8))
    }

    protected fun button(label: String, click: () -> Unit) = page.addView(buttonView(label, click))

    protected fun buttonView(label: String, click: () -> Unit) = Button(this).apply {
        text = label
        isAllCaps = false
        setOnClickListener { click() }
        layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply { topMargin = dp(6) }
    }

    /** One row of a list: a line, and a smaller one below it. */
    protected fun row(title: String, detail: String, lines: Int, click: () -> Unit, hold: (() -> Unit)? = null) = page.addView(LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(4), dp(12), dp(4), dp(12))
        val touch = TypedValue()
        theme.resolveAttribute(android.R.attr.selectableItemBackground, touch, true)
        setBackgroundResource(touch.resourceId)
        addView(TextView(context).apply {
            text = title
            textSize = 16f
            maxLines = lines
            ellipsize = android.text.TextUtils.TruncateAt.END
        })
        addView(TextView(context).apply {
            text = detail
            textSize = 13f
            alpha = 0.65f
        })
        setOnClickListener { click() }
        if (hold != null) {
            setOnLongClickListener {
                hold()
                true
            }
        }
    })

    /** Under a list's name: whether it is the same as on the PC right now. */
    protected fun linkState(offline: String): String {
        val pc = Store(this).pc ?: return "Not paired with a PC: open IslandX to pair."
        return when (LinkService.current?.syncs) {
            true -> "The same on ${pc.name}."
            false -> "${pc.name} doesn't share them: update IslandX there, or turn it on in its Settings > Phone."
            null -> "${pc.name} isn't linked now. $offline"
        }
    }

    protected fun ago(at: Long): String = android.text.format.DateUtils.getRelativeTimeSpanString(at).toString()

    protected fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_SHORT).show()

    protected fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()
}
