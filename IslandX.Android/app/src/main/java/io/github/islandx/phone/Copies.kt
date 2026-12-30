package io.github.islandx.phone

/** A text in the PC's clipboard history; [id] is its fingerprint. */
data class Copy(val id: String, val text: String, val pinned: Boolean, val at: Long)

/**
 * The texts in the PC's clipboard history, which has what the phone sent too. As on the PC they are kept in memory
 * only; the PC says which there are after every change, and this asks for the ones it doesn't have. Safe from any thread.
 */
object Copies {
    private var texts = mapOf<String, String>()
    private var items: List<SyncItem>? = null

    /** The PC said what it has, or that it keeps no history; false until then. */
    @Volatile var isKnown = false
        private set

    /** Called on any thread. */
    @Volatile var onChange: (() -> Unit)? = null

    /** Null when the PC's clipboard history is off (or not [isKnown]). */
    val all: List<Copy>?
        @Synchronized get() = items?.mapNotNull { i -> texts[i.id]?.let { Copy(i.id, it, i.pinned, i.at) } }

    /** The PC's list, in its order; null when its history is off. What to ask it for. */
    fun listed(list: List<SyncItem>?): List<Msg> {
        val missing: List<String>
        synchronized(this) {
            items = list
            val ids = list.orEmpty().map { it.id }
            texts = texts.filterKeys { it in ids }
            missing = ids - texts.keys
            isKnown = true
        }
        onChange?.invoke()
        return if (missing.isEmpty()) emptyList() else listOf(Msg("copy-get", ids = missing))
    }

    fun arrived(message: Msg) {
        synchronized(this) {
            val id = message.id ?: return
            if (items.orEmpty().none { it.id == id }) return
            texts = texts + (id to (message.text ?: return))
        }
        onChange?.invoke()
    }

    /** The PC was forgotten. */
    @Synchronized
    fun forget() {
        items = null
        texts = emptyMap()
        isKnown = false
    }
}
