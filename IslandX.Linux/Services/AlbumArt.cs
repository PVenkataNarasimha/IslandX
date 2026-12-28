using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using IslandX.Core;

namespace IslandX.Linux.Services;

/// <summary>What a music player is playing.</summary>
sealed record Track(string Player, string AppName, string Title, string Artist, string ArtUrl, string TrackId, MediaTimeline Timeline,
    bool IsPlaying, bool CanPrevious, bool CanNext, bool CanPlayPause, bool CanSeek, bool FromBrowser);

/// <summary>The current track's picture: a file the player wrote, or an https address (Spotify's are on its own servers).</summary>
sealed class AlbumArt : IDisposable
{
    const int MaxBytes = 8 * 1024 * 1024;

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxBytes };
    string _url = "";

    public Bitmap? Picture { get; private set; }

    /// <summary>The picture's main colour (<see cref="ArtColor"/>), or null.</summary>
    public string? Hex { get; private set; }

    /// <summary>True when there is another picture now, or none any more.</summary>
    public async Task<bool> LoadAsync(string url)
    {
        if (url == _url)
        {
            return false;
        }
        _url = url;
        Bitmap? art = null;
        string? hex = null;
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && await BytesAsync(uri) is { } bytes)
            {
                (art, hex) = await Task.Run(() => Decode(bytes));
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"IslandX: no album picture ({e.Message}).");
        }
        // The old one isn't disposed here: a frame being drawn may still use it.
        (Picture, Hex) = (art, hex);
        return true;
    }

    async Task<byte[]?> BytesAsync(Uri uri)
    {
        if (uri.IsFile)
        {
            var file = new FileInfo(uri.LocalPath);
            return file.Exists && file.Length <= MaxBytes ? await File.ReadAllBytesAsync(file.FullName) : null;
        }
        return uri.Scheme == Uri.UriSchemeHttps ? await _http.GetByteArrayAsync(uri) : null;
    }

    static (Bitmap, string?) Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var art = Bitmap.DecodeToWidth(stream, 240);
        using var small = art.CreateScaledBitmap(new PixelSize(32, 32));
        var pixels = new byte[32 * 32 * 4];
        unsafe
        {
            fixed (byte* p = pixels)
            {
                small.CopyPixels(new PixelRect(0, 0, 32, 32), (nint)p, pixels.Length, 32 * 4);
            }
        }
        if (small.Format == PixelFormats.Rgba8888)
        {
            for (int i = 0; i < pixels.Length; i += 4)
            {
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }
        }
        return (art, ArtColor.Pick(pixels));
    }

    public void Dispose() => _http.Dispose();
}
