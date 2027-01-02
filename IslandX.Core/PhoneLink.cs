using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IslandX.Core;

/// <summary>
/// The link between IslandX on a PC and IslandX on a phone, over the local network: frames, keys and messages.
/// <para>
/// Pairing: the phone commits to its key and a nonce, the PC answers with its own, the phone opens its
/// commitment, and both show a six-digit code worked out from the shared secret. The user checks that the two
/// codes match. Because the phone committed first, a device in the middle can't choose keys that make them match.
/// </para>
/// <para>
/// Every later connection mixes the paired key with a fresh key exchange (so a key found later doesn't open what
/// was recorded before), and each direction is sealed with AES-GCM under its own key, the frames numbered.
/// </para>
/// The phone (IslandX.Android) does exactly the same; the shared test values in the tests hold both to it.
/// </summary>
public static class PhoneLink
{
    public const int Port = 47811;
    public const string ServiceType = "_islandx._tcp";

    /// <summary>A long text fits; more is refused, so a peer can't make the other side allocate without end.</summary>
    public const int MaxFrame = 1 << 20;

    /// <summary>
    /// Enough for every message before a phone has shown that it is paired. Until then anything on the network can
    /// connect: many connections must not each make the PC set a long frame's memory aside.
    /// </summary>
    public const int MaxFirstFrame = 1 << 14;

    public const int MaxText = ClipboardHistory.MaxLength;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Frames: the length in four bytes, big-endian, then that many bytes.

    public static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancel)
    {
        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancel);
        await stream.FlushAsync(cancel);
    }

    /// <summary>Null when the other side closed the connection between frames.</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancel, int max = MaxFrame)
    {
        var length = new byte[4];
        int read = await stream.ReadAtLeastAsync(length, 4, throwOnEndOfStream: false, cancel);
        if (read == 0)
        {
            return null;
        }
        if (read < 4)
        {
            throw new EndOfStreamException();
        }
        int size = BinaryPrimitives.ReadInt32BigEndian(length);
        if (size < 0 || size > max)
        {
            throw new InvalidDataException("The frame is too long.");
        }
        var payload = new byte[size];
        await stream.ReadExactlyAsync(payload, cancel);
        return payload;
    }

    // Messages: small JSON objects; sealed ones after the handshake.

    public static byte[] Encode(LinkMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Json);

    /// <summary>Null for anything that isn't a message.</summary>
    public static LinkMessage? Decode(byte[] payload)
    {
        try
        {
            return JsonSerializer.Deserialize<LinkMessage>(payload, Json) is { Type.Length: > 0 } m ? m : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Keys

    public static ECDiffieHellman NewKey() => ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

    /// <summary>The public key as 65 bytes: 4, then X and Y.</summary>
    public static byte[] PublicKey(ECDiffieHellman key)
    {
        var p = key.ExportParameters(includePrivateParameters: false);
        return [0x04, .. p.Q.X!, .. p.Q.Y!];
    }

    /// <summary>The shared secret: the X of the shared point. Throws for a key that isn't a point of the curve.</summary>
    public static byte[] Agree(ECDiffieHellman mine, byte[] theirs)
    {
        if (theirs is not { Length: 65 } || theirs[0] != 0x04)
        {
            throw new CryptographicException("That isn't a P-256 public key.");
        }
        try
        {
            using var other = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = theirs[1..33], Y = theirs[33..] },
            });
            return mine.DeriveRawSecretAgreement(other.PublicKey);
        }
        catch (PlatformNotSupportedException e)
        {
            // Windows says this for a point off the curve; Linux throws a CryptographicException itself.
            throw new CryptographicException("That key isn't a point of the curve.", e);
        }
    }

    public static byte[] Nonce() => RandomNumberGenerator.GetBytes(16);

    public static byte[] Commitment(byte[] publicKey, byte[] nonce) => SHA256.HashData([.. publicKey, .. nonce]);

    public static bool Opens(byte[] commitment, byte[] publicKey, byte[] nonce) =>
        CryptographicOperations.FixedTimeEquals(commitment, Commitment(publicKey, nonce));

    /// <summary>The key the two keep, and the code both screens show ("042137").</summary>
    public static (byte[] Key, string Code) Pair(byte[] secret, byte[] phoneKey, byte[] pcKey, byte[] phoneNonce, byte[] pcNonce)
    {
        byte[] salt = [.. phoneNonce, .. pcNonce];
        byte[] key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, [.. "IslandX pair key"u8, .. phoneKey, .. pcKey]);
        byte[] code = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 4, salt, [.. "IslandX pair code"u8, .. phoneKey, .. pcKey]);
        return (key, (BinaryPrimitives.ReadUInt32BigEndian(code) % 1_000_000).ToString("D6", CultureInfo.InvariantCulture));
    }

    /// <summary>One connection's keys, one for each direction, from the paired key and the connection's fresh exchange.</summary>
    public static (byte[] PhoneToPc, byte[] PcToPhone) SessionKeys(byte[] pairedKey, byte[] fresh, byte[] phoneKey, byte[] pcKey, byte[] phoneNonce, byte[] pcNonce)
    {
        byte[] secret = [.. pairedKey, .. fresh];
        byte[] salt = [.. phoneNonce, .. pcNonce];
        return (HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, [.. "IslandX phone to PC"u8, .. phoneKey, .. pcKey]),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, [.. "IslandX PC to phone"u8, .. phoneKey, .. pcKey]));
    }
}

/// <summary>
/// One message. "t" says what it is: pair, pair-key, pair-open, pair-ok, pair-no; hello, unknown; then, sealed,
/// ready, clip, ping, pong, a file's file, file-part, file-end, file-stop (see <see cref="FileInbox"/>), and from
/// the phone, notice (a notification: the app's name and its text) and battery. The same notes and copies on both:
/// from the phone sync, note-get, note-put, note-del, copy-get, copy-pin, copy-del; from the PC notes, note, copies,
/// copy (see <see cref="PhoneSync"/>).
/// </summary>
public sealed record LinkMessage
{
    [JsonPropertyName("t")]
    public string Type { get; init; } = "";

    /// <summary>The sender's id: made once, kept.</summary>
    public string? Id { get; init; }

    /// <summary>The sender's name, for the other's screen ("Galaxy A80", "charan-laptop").</summary>
    public string? Name { get; init; }

    /// <summary>A public key, base64.</summary>
    public string? Key { get; init; }

    public string? Nonce { get; init; }

    public string? Commit { get; init; }

    public string? Text { get; init; }

    /// <summary>The PC's island colours, so the phone's island looks the same: background, text, accent.</summary>
    public string[]? Colors { get; init; }

    /// <summary>A file's length in bytes.</summary>
    public long? Size { get; init; }

    /// <summary>A file's type ("image/jpeg"), so the phone puts photos and videos where its gallery finds them.</summary>
    public string? Mime { get; init; }

    /// <summary>A part of a file (base64 in the JSON).</summary>
    public byte[]? Data { get; init; }

    /// <summary>A whole file's SHA-256, base64: what arrived is what was sent.</summary>
    public string? Hash { get; init; }

    /// <summary>The phone's battery, 0 to 100 ("battery").</summary>
    public int? Level { get; init; }

    /// <summary>The phone is charging ("battery").</summary>
    public bool? Charging { get; init; }

    /// <summary>
    /// In "ready": the id of the PC's notes, when it keeps notes and copies the same on the phone. Another id than the
    /// phone knows means other notes (a new PC, or its file was lost): the phone then adds its own to them.
    /// </summary>
    public string? Notes { get; init; }

    /// <summary>All notes ("notes") or copied texts ("copies") there are on the PC.</summary>
    public List<SyncItem>? Items { get; init; }

    /// <summary>What to send ("note-get", "copy-get"), or the fingerprints the phone knew a note by ("note-put", "note-del").</summary>
    public string[]? Ids { get; init; }

    /// <summary>A note or copy is pinned.</summary>
    public bool? Pinned { get; init; }

    /// <summary>When a note was changed: milliseconds since 1970.</summary>
    public long? At { get; init; }
}

/// <summary>A note or a copied text in the PC's list. A copy's id is the fingerprint of its text.</summary>
public sealed record SyncItem(string Id, string? Hash = null, bool? Pinned = null, long? At = null);

/// <summary>The one-time code in a message ("Your OTP is 482913"), so it can be copied on the PC at once.</summary>
public static partial class OneTimeCode
{
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(otp|code|passcode|password|pin|verification|verify|token|one[- ]time|login|sign[- ]in)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Keyword();

    /// <summary>
    /// Four to eight digits, or three and three. Not an amount ("INR 2500", "₹2500", "2500.00"), a date or time,
    /// or the end of a card's or account's number ("XX1234", "ending 1234"). A full stop after it ends the sentence.
    /// </summary>
    [System.Text.RegularExpressions.GeneratedRegex(
        @"(?<![\d₹$€£]|\p{L}|\d[-.,:/]|[₹$€£] |\b(rs|inr|usd|eur|gbp)[. ]{1,2}|\bending( in| with)? )(?<code>\d{4,8}|\d{3}[- ]\d{3})(?!\d|\p{L}|%|[-.,:/]\d)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Digits();

    /// <summary>The code, without a space or dash in it; null when the text has no code word or no code.</summary>
    public static string? Find(string? text)
    {
        if (text is null || !Keyword().IsMatch(text))
        {
            return null;
        }
        var m = Digits().Match(text);
        return m.Success ? m.Groups["code"].Value.Replace(" ", "").Replace("-", "") : null;
    }
}

/// <summary>What is worth telling about the phone's battery: once on the way down at 20% and at 10%, and once full.</summary>
public sealed class PhoneBattery
{
    int? _level;

    /// <summary>The phone reported its battery. Null when there is nothing to tell; the first report is the starting point.</summary>
    public string? Report(int level, bool charging)
    {
        int? before = _level;
        _level = level;
        return before is not int was ? null
            : !charging && ((was > 20 && level <= 20) || (was > 10 && level <= 10)) ? "Phone battery low"
            : charging && was < 100 && level == 100 ? "Phone charged"
            : null;
    }
}

/// <summary>
/// One direction of a connection: AES-256-GCM with the frame's number as its nonce, so a frame can't be
/// replayed, dropped or put in another place without the other side noticing.
/// </summary>
public sealed class LinkCipher(byte[] key) : IDisposable
{
    const int TagSize = 16;

    readonly AesGcm _aes = new(key, TagSize);
    ulong _count;

    public byte[] Seal(ReadOnlySpan<byte> plain)
    {
        var sealedFrame = new byte[plain.Length + TagSize];
        _aes.Encrypt(NonceFor(_count++), plain, sealedFrame.AsSpan(0, plain.Length), sealedFrame.AsSpan(plain.Length));
        return sealedFrame;
    }

    /// <summary>Null when the frame was changed, or isn't the next one.</summary>
    public byte[]? Open(ReadOnlySpan<byte> sealedFrame)
    {
        if (sealedFrame.Length < TagSize)
        {
            return null;
        }
        var plain = new byte[sealedFrame.Length - TagSize];
        try
        {
            _aes.Decrypt(NonceFor(_count), sealedFrame[..plain.Length], sealedFrame[plain.Length..], plain);
        }
        catch (CryptographicException)
        {
            return null;
        }
        _count++;
        return plain;
    }

    /// <summary>Twelve bytes: four zeros, then the number, big-endian.</summary>
    static byte[] NonceFor(ulong count)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), count);
        return nonce;
    }

    public void Dispose() => _aes.Dispose();
}
