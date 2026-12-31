package io.github.islandx.phone

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.math.BigInteger
import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.interfaces.ECPublicKey
import java.security.spec.ECFieldFp
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import java.util.Locale
import javax.crypto.Cipher
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * The link with IslandX on the PC: frames, keys and messages, exactly as IslandX.Core/PhoneLink.cs has them.
 * Pairing: the phone commits to its key, the PC answers with its own, the phone opens its commitment, and both
 * show a six-digit code from the shared secret. Every connection then mixes the paired key with a fresh
 * exchange, and each direction is sealed with AES-GCM, the frames numbered.
 */
object Link {
    const val PORT = 47811
    const val SERVICE_TYPE = "_islandx._tcp"
    const val MAX_FRAME = 1 shl 20
    const val MAX_TEXT = 20_000

    private val random = SecureRandom()

    // Frames: the length in four bytes, big-endian, then that many bytes.

    fun writeFrame(out: OutputStream, payload: ByteArray) {
        out.write(ByteBuffer.allocate(4 + payload.size).putInt(payload.size).put(payload).array())
        out.flush()
    }

    /** Null when the PC closed the connection between frames. */
    fun readFrame(input: InputStream): ByteArray? {
        val length = ByteArray(4)
        val read = readFully(input, length)
        if (read == 0) return null
        if (read < 4) throw EOFException()
        val size = ByteBuffer.wrap(length).int
        if (size < 0 || size > MAX_FRAME) throw IOException("The frame is too long.")
        val payload = ByteArray(size)
        if (readFully(input, payload) < size) throw EOFException()
        return payload
    }

    private fun readFully(input: InputStream, buffer: ByteArray): Int {
        var done = 0
        while (done < buffer.size) {
            val n = input.read(buffer, done, buffer.size - done)
            if (n < 0) break
            done += n
        }
        return done
    }

    // Keys

    fun newKey(): KeyPair = KeyPairGenerator.getInstance("EC").run {
        initialize(ECGenParameterSpec("secp256r1"))
        generateKeyPair()
    }

    /** The public key as 65 bytes: 4, then X and Y. */
    fun publicKey(key: KeyPair): ByteArray {
        val w = (key.public as ECPublicKey).w
        return byteArrayOf(4) + fixed(w.affineX) + fixed(w.affineY)
    }

    private fun fixed(n: BigInteger): ByteArray {
        val bytes = n.toByteArray()
        return when {
            bytes.size == 32 -> bytes
            bytes.size > 32 -> bytes.copyOfRange(bytes.size - 32, bytes.size)
            else -> ByteArray(32 - bytes.size) + bytes
        }
    }

    /** The shared secret: the X of the shared point. Throws for a key that isn't a point of the curve. */
    fun agree(mine: KeyPair, theirs: ByteArray): ByteArray {
        if (theirs.size != 65 || theirs[0] != 4.toByte()) throw GeneralSecurityException("That isn't a P-256 public key.")
        val params = (mine.public as ECPublicKey).params
        val x = BigInteger(1, theirs.copyOfRange(1, 33))
        val y = BigInteger(1, theirs.copyOfRange(33, 65))
        val curve = params.curve
        val p = (curve.field as ECFieldFp).p
        if (x >= p || y >= p || y.pow(2).mod(p) != (x.pow(3) + curve.a * x + curve.b).mod(p)) {
            throw GeneralSecurityException("That key isn't on the curve.")
        }
        val other = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(ECPoint(x, y), params))
        return KeyAgreement.getInstance("ECDH").run {
            init(mine.private)
            doPhase(other, true)
            generateSecret()
        }
    }

    fun nonce(): ByteArray = ByteArray(16).also { random.nextBytes(it) }

    fun commitment(publicKey: ByteArray, nonce: ByteArray): ByteArray =
        MessageDigest.getInstance("SHA-256").digest(publicKey + nonce)

    /** The key the two keep, and the code both screens show ("042137"). */
    fun pair(secret: ByteArray, phoneKey: ByteArray, pcKey: ByteArray, phoneNonce: ByteArray, pcNonce: ByteArray): Pair<ByteArray, String> {
        val salt = phoneNonce + pcNonce
        val key = hkdf(secret, 32, salt, "IslandX pair key".toByteArray() + phoneKey + pcKey)
        val code = hkdf(secret, 4, salt, "IslandX pair code".toByteArray() + phoneKey + pcKey)
        val number = ByteBuffer.wrap(code).int.toLong() and 0xFFFFFFFFL
        return key to String.format(Locale.ROOT, "%06d", number % 1_000_000)
    }

    /** One connection's keys: phone to PC, and PC to phone. */
    fun sessionKeys(paired: ByteArray, fresh: ByteArray, phoneKey: ByteArray, pcKey: ByteArray, phoneNonce: ByteArray, pcNonce: ByteArray): Pair<ByteArray, ByteArray> {
        val secret = paired + fresh
        val salt = phoneNonce + pcNonce
        return hkdf(secret, 32, salt, "IslandX phone to PC".toByteArray() + phoneKey + pcKey) to
            hkdf(secret, 32, salt, "IslandX PC to phone".toByteArray() + phoneKey + pcKey)
    }

    /** HKDF with SHA-256 (RFC 5869). */
    fun hkdf(secret: ByteArray, length: Int, salt: ByteArray, info: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(salt, "HmacSHA256"))
        val prk = mac.doFinal(secret)
        mac.init(SecretKeySpec(prk, "HmacSHA256"))
        var block = ByteArray(0)
        var out = ByteArray(0)
        var i = 1
        while (out.size < length) {
            mac.update(block)
            mac.update(info)
            mac.update(i.toByte())
            block = mac.doFinal()
            out += block
            i++
        }
        return out.copyOf(length)
    }
}

/**
 * One direction of a connection: AES-256-GCM with the frame's number as its nonce, so a frame can't be
 * replayed, dropped or put in another place without the other side noticing.
 */
class LinkCipher(key: ByteArray) {
    private val key = SecretKeySpec(key, "AES")
    private var count = 0L

    @Synchronized
    fun seal(plain: ByteArray): ByteArray = cipher(Cipher.ENCRYPT_MODE, count++).doFinal(plain)

    /** Null when the frame was changed, or isn't the next one. */
    @Synchronized
    fun open(sealed: ByteArray): ByteArray? {
        if (sealed.size < 16) return null
        return try {
            cipher(Cipher.DECRYPT_MODE, count).doFinal(sealed).also { count++ }
        } catch (e: GeneralSecurityException) {
            null
        }
    }

    /** Twelve bytes: four zeros, then the number, big-endian. */
    private fun cipher(mode: Int, number: Long): Cipher = Cipher.getInstance("AES/GCM/NoPadding").apply {
        init(mode, key, GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(number).array()))
    }
}

/** One message, as JSON: "t" says what it is (see LinkMessage in IslandX.Core/PhoneLink.cs). */
data class Msg(
    val t: String,
    val id: String? = null,
    val name: String? = null,
    val key: String? = null,
    val nonce: String? = null,
    val commit: String? = null,
    val text: String? = null,
    val colors: List<String>? = null,
    /** A file's length in bytes, its type, a part of it, and the whole one's SHA-256 (see Files). */
    val size: Long? = null,
    val mime: String? = null,
    val data: ByteArray? = null,
    val hash: String? = null,
    /** The phone's battery, 0 to 100, and whether it charges ("battery"). */
    val level: Int? = null,
    val charging: Boolean? = null,
    /** Notes and copies, the same on both (see Notes and Copies): the PC's notes' id, what it has, what is asked for or known. */
    val notes: String? = null,
    val items: List<SyncItem>? = null,
    val ids: List<String>? = null,
    val pinned: Boolean? = null,
    /** When a note was changed: milliseconds since 1970. */
    val at: Long? = null,
) {
    fun encode(): ByteArray {
        val o = JSONObject().put("t", t)
        id?.let { o.put("id", it) }
        name?.let { o.put("name", it) }
        key?.let { o.put("key", it) }
        nonce?.let { o.put("nonce", it) }
        commit?.let { o.put("commit", it) }
        text?.let { o.put("text", it) }
        colors?.let { o.put("colors", JSONArray(it)) }
        size?.let { o.put("size", it) }
        mime?.let { o.put("mime", it) }
        data?.let { o.put("data", PcLink.base64(it)) }
        hash?.let { o.put("hash", it) }
        level?.let { o.put("level", it) }
        charging?.let { o.put("charging", it) }
        notes?.let { o.put("notes", it) }
        items?.let { o.put("items", JSONArray(it.map { i -> i.json() })) }
        ids?.let { o.put("ids", JSONArray(it)) }
        pinned?.let { o.put("pinned", it) }
        at?.let { o.put("at", it) }
        return o.toString().toByteArray(Charsets.UTF_8)
    }

    companion object {
        /** Null for anything that isn't a message. */
        fun decode(bytes: ByteArray): Msg? = try {
            val o = JSONObject(String(bytes, Charsets.UTF_8))
            val colors = o.optJSONArray("colors")?.let { a -> List(a.length()) { a.optString(it) } }
            o.text("t")?.let {
                Msg(
                    it, o.text("id"), o.text("name"), o.text("key"), o.text("nonce"), o.text("commit"), o.text("text"), colors,
                    if (o.has("size") && !o.isNull("size")) o.getLong("size") else null, o.text("mime"),
                    o.text("data")?.let { d -> PcLink.unbase64(d) }, o.text("hash"),
                    if (o.has("level") && !o.isNull("level")) o.getInt("level") else null,
                    if (o.has("charging") && !o.isNull("charging")) o.getBoolean("charging") else null,
                    notes = o.text("notes"),
                    items = o.optJSONArray("items")?.let { a -> List(a.length()) { i -> SyncItem.of(a.getJSONObject(i)) } },
                    ids = o.optJSONArray("ids")?.let { a -> List(a.length()) { i -> a.optString(i) } },
                    pinned = if (o.has("pinned") && !o.isNull("pinned")) o.getBoolean("pinned") else null,
                    at = if (o.has("at") && !o.isNull("at")) o.getLong("at") else null,
                )
            }
        } catch (e: JSONException) {
            null
        } catch (e: IllegalArgumentException) {
            null // Not base64.
        }

        private fun JSONObject.text(name: String): String? = if (has(name) && !isNull(name)) optString(name).ifEmpty { null } else null
    }
}

/** A note or a copied text in the PC's list: a note with its content's fingerprint; a copy's id is its fingerprint. */
data class SyncItem(val id: String, val hash: String? = null, val pinned: Boolean = false, val at: Long = 0) {
    fun json(): JSONObject = JSONObject().put("id", id).putOpt("hash", hash).put("pinned", pinned).put("at", at)

    companion object {
        fun of(o: JSONObject) = SyncItem(
            o.getString("id"), if (o.isNull("hash")) null else o.optString("hash"), o.optBoolean("pinned"), o.optLong("at"),
        )
    }
}
