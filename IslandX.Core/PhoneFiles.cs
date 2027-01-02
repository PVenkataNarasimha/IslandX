using System.Security.Cryptography;

namespace IslandX.Core;

/// <summary>A file arrived from the other side (<see cref="Path"/>), or didn't (<see cref="Problem"/>).</summary>
public sealed record FileArrival(string Name, long Size, string? Path, string? Problem);

/// <summary>
/// Files over the link, both ways, in sealed frames like everything else: "file" (its id, name, size and type),
/// then "file-part"s of <see cref="PartSize"/> bytes, then "file-end" with the SHA-256 of the whole. A file is
/// written beside the others under a hidden name and only takes its own name once the size and the hash match.
/// Either side ends one early with "file-stop".
/// </summary>
public static class PhoneFiles
{
    /// <summary>A part fits a frame easily as base64: 192 KB is 256 KB of text.</summary>
    public const int PartSize = 192 * 1024;

    /// <summary>A long video fits; more is refused, so the phone can't fill the PC's disk by mistake.</summary>
    public const long MaxSize = 8L << 30;

    /// <summary>The messages that send <paramref name="file"/> as <paramref name="name"/>, one at a time.</summary>
    public static async IAsyncEnumerable<LinkMessage> Messages(Stream file, string id, string name, string? mime,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel = default)
    {
        yield return new LinkMessage { Type = "file", Id = id, Name = name, Size = file.Length, Mime = mime };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[PartSize];
        int read;
        while ((read = await file.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancel)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            yield return new LinkMessage { Type = "file-part", Id = id, Data = buffer[..read] };
        }
        yield return new LinkMessage { Type = "file-end", Id = id, Hash = Convert.ToBase64String(hash.GetHashAndReset()) };
    }

    /// <summary>File systems take 255 bytes, and a letter of many scripts is three: this leaves room for " (2)".</summary>
    const int MaxNameBytes = 240;

    /// <summary>
    /// A name that is safe as a file name here: no folders, no hidden file, nothing a file system refuses,
    /// not too long, and "file" for nothing at all.
    /// </summary>
    public static string SafeName(string? name)
    {
        // Not Path.GetFileName: on Windows it also cuts at a drive's "C:".
        string n = (name ?? "").Replace('\\', '/');
        n = n[(n.LastIndexOf('/') + 1)..];
        n = new string([.. n.Select(c => c < ' ' || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c)]).Trim().TrimStart('.');
        if (n.Length == 0)
        {
            return "file";
        }
        // Windows keeps these names for devices, whatever comes after a dot: a file moved to "NUL" is gone.
        string first = n.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (first is "CON" or "PRN" or "AUX" or "NUL" || (first.Length == 4 && first[..3] is "COM" or "LPT" && first[3] is (>= '0' and <= '9') or '¹' or '²' or '³'))
        {
            n = "_" + n;
        }
        string ext = System.IO.Path.GetExtension(n) is { Length: > 0 and <= 10 } e ? e : "";
        string stem = n[..^ext.Length];
        return Shorten(stem, 120 - ext.Length, MaxNameBytes - System.Text.Encoding.UTF8.GetByteCount(ext)) + ext;
    }

    /// <summary>The start of <paramref name="text"/> that fits, cut between whole characters.</summary>
    static string Shorten(string text, int length, int bytes)
    {
        int end = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            bytes -= rune.Utf8SequenceLength;
            if (bytes < 0 || end + rune.Utf16SequenceLength > length)
            {
                break;
            }
            end += rune.Utf16SequenceLength;
        }
        return text[..end];
    }

    /// <summary>Photos and videos go where the phone's gallery finds them; the rest to its Downloads.</summary>
    public static string? MimeOf(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".m4a" => "audio/mp4",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".zip" => "application/zip",
        ".apk" => "application/vnd.android.package-archive",
        _ => null,
    };

    /// <summary>"3.4 MB"</summary>
    public static string SizeText(long bytes) => bytes switch
    {
        < 1 << 20 => $"{Math.Max(1, bytes >> 10)} KB",
        < 1 << 30 => $"{bytes / (double)(1 << 20):0.#} MB",
        _ => $"{bytes / (double)(1 << 30):0.##} GB",
    };

    /// <summary>A file's name while it arrives.</summary>
    public static string TempName() => $"{TempStart}{Guid.NewGuid():N}.part";

    /// <summary>Told apart from a browser's download, which the island tells in its own way.</summary>
    public static bool IsTempName(string name) => name.StartsWith(TempStart, StringComparison.Ordinal);

    const string TempStart = ".islandx-";

    /// <summary>"photo.jpg", else "photo (2).jpg", and so on: never over a file that is there.</summary>
    public static string FreePath(string folder, string name)
    {
        string path = System.IO.Path.Combine(folder, name);
        string stem = System.IO.Path.GetFileNameWithoutExtension(name), ext = System.IO.Path.GetExtension(name);
        for (int i = 2; File.Exists(path); i++)
        {
            path = System.IO.Path.Combine(folder, $"{stem} ({i}){ext}");
        }
        return path;
    }
}

/// <summary>
/// The files arriving on one connection (see <see cref="PhoneFiles"/>), written to <paramref name="folder"/>.
/// One thread at a time: the connection's reader.
/// </summary>
public sealed class FileInbox(string folder) : IDisposable
{
    sealed class Incoming(string name, long size, string temp, FileStream file) : IDisposable
    {
        public string Name { get; } = name;
        public long Size { get; } = size;
        public string Temp { get; } = temp;
        public FileStream File { get; } = file;
        public IncrementalHash Hash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        public void Dispose()
        {
            File.Dispose();
            Hash.Dispose();
        }
    }

    readonly Dictionary<string, Incoming> _open = [];

    /// <summary>A file started arriving: its name and size.</summary>
    public event Action<string, long>? Started;

    /// <summary>
    /// Takes a file's message. Returns how a file ended when this message ended one, else null. Writing fails
    /// as an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>: the file then ends here.
    /// </summary>
    public async Task<FileArrival?> TakeAsync(LinkMessage message, CancellationToken cancel)
    {
        if (message.Id is not { Length: > 0 and <= 64 } id)
        {
            return null;
        }
        switch (message.Type)
        {
            case "file":
                Drop(id);
                string name = PhoneFiles.SafeName(message.Name);
                long size = message.Size ?? -1;
                if (size is < 0 or > PhoneFiles.MaxSize)
                {
                    return new FileArrival(name, size, null, "too big");
                }
                try
                {
                    Directory.CreateDirectory(folder);
                    string temp = Path.Combine(folder, PhoneFiles.TempName());
                    var file = new FileStream(temp, new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Options = FileOptions.Asynchronous,
                        PreallocationSize = size,
                    });
                    _open[id] = new Incoming(name, size, temp, file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return new FileArrival(name, size, null, e.Message);
                }
                Started?.Invoke(name, size);
                return null;
            case "file-part" when _open.GetValueOrDefault(id) is { } f && message.Data is { } data:
                if (f.File.Length + data.Length > f.Size)
                {
                    Drop(id);
                    return new FileArrival(f.Name, f.Size, null, "longer than it said");
                }
                try
                {
                    f.Hash.AppendData(data);
                    await f.File.WriteAsync(data, cancel);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Drop(id);
                    return new FileArrival(f.Name, f.Size, null, e.Message);
                }
                return null;
            case "file-end" when _open.Remove(id, out var f):
                using (f)
                {
                    bool whole = f.File.Length == f.Size
                        && message.Hash is { } h && Convert.ToBase64String(f.Hash.GetHashAndReset()) == h;
                    f.File.Dispose();
                    if (!whole)
                    {
                        Delete(f.Temp);
                        return new FileArrival(f.Name, f.Size, null, "it changed on the way");
                    }
                    try
                    {
                        string path = PhoneFiles.FreePath(folder, f.Name);
                        File.Move(f.Temp, path);
                        return new FileArrival(f.Name, f.Size, path, null);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Delete(f.Temp);
                        return new FileArrival(f.Name, f.Size, null, e.Message);
                    }
                }
            case "file-stop" when _open.GetValueOrDefault(id) is { } f:
                Drop(id);
                return new FileArrival(f.Name, f.Size, null, message.Text ?? "stopped on the other side");
        }
        return null;
    }

    void Drop(string id)
    {
        if (_open.Remove(id, out var f))
        {
            f.Dispose();
            Delete(f.Temp);
        }
    }

    static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left as a hidden .part file.
        }
    }

    /// <summary>The connection ended: what was still arriving goes.</summary>
    public void Dispose()
    {
        foreach (string id in _open.Keys.ToList())
        {
            Drop(id);
        }
    }
}
