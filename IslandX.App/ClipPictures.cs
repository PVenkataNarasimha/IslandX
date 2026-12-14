using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IslandX.Core;

namespace IslandX.App;

/// <summary>
/// Copied pictures for clipboard history. To keep memory small a picture is made smaller to at most
/// <see cref="ClipboardHistory.MaxPictureSide"/> pixels on its longer side and kept compressed: PNG,
/// or JPEG for an opaque picture whose PNG would pass <see cref="JpegAbove"/> (photos), so one picture
/// is usually well under a megabyte. The history keeps at most <see cref="ClipboardHistory.MaxPictures"/>
/// of them besides pinned ones. Everything here runs on any thread and returns frozen bitmaps.
/// </summary>
static class ClipPictures
{
    const int JpegAbove = 1024 * 1024;

    /// <summary>Pictures that still take more than this, compressed, are not kept.</summary>
    const int MaxBytes = 8 * 1024 * 1024;

    static readonly ConditionalWeakTable<ClipPicture, BitmapSource> Thumbnails = [];

    /// <summary>The picture as it will be kept, before compressing, and the hash of those pixels.</summary>
    public static (BitmapSource Pixels, string Hash, bool Opaque) Shrink(BgraPixels copied)
    {
        bool opaque = true;
        for (int i = 3; i < copied.Pixels.Length && opaque; i += 4)
        {
            opaque = copied.Pixels[i] == 255;
        }
        byte[] pixels = copied.Pixels;
        int width = copied.Width, height = copied.Height;
        double scale = Math.Min(1, (double)ClipboardHistory.MaxPictureSide / Math.Max(width, height));
        if (scale < 1)
        {
            var original = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            (pixels, width, height) = Bgra(new TransformedBitmap(original, new ScaleTransform(scale, scale)));
        }
        var kept = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        kept.Freeze();
        return (kept, Hash(pixels, width, height), opaque);
    }

    /// <summary>
    /// The compressed picture to keep, or null when it is too big even so. When it becomes a JPEG the hash
    /// is of the pixels the JPEG gives back, so putting it back on the clipboard finds this same item.
    /// </summary>
    public static ClipPicture? Compress(BitmapSource pixels, string hash, bool opaque)
    {
        var frame = opaque ? new FormatConvertedBitmap(pixels, PixelFormats.Bgr32, null, 0) : pixels;
        byte[] data = Encode(new PngBitmapEncoder(), frame);
        if (opaque && data.Length > JpegAbove)
        {
            data = Encode(new JpegBitmapEncoder { QualityLevel = 90 }, frame);
            var (decoded, width, height) = Bgra(Decode(data));
            hash = Hash(decoded, width, height);
        }
        return data.Length > MaxBytes ? null : new ClipPicture(data, pixels.PixelWidth, pixels.PixelHeight, hash);
    }

    /// <summary>The kept picture at full size, to put back on the clipboard.</summary>
    public static BitmapSource Decode(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>A small copy for the list (made once per picture), or null if it can't be read.</summary>
    public static BitmapSource? Thumbnail(ClipPicture picture)
    {
        if (Thumbnails.TryGetValue(picture, out var made))
        {
            return made;
        }
        try
        {
            using var stream = new MemoryStream(picture.Data, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 64; // Shown 32 high: sharp at 200 % scale.
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            Thumbnails.AddOrUpdate(picture, image);
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or IOException or FileFormatException)
        {
            return null;
        }
    }

    /// <summary>The pixels in 32-bit BGRA, the same layout the clipboard reader gives.</summary>
    static (byte[] Pixels, int Width, int Height) Bgra(BitmapSource source)
    {
        if (source.Format != PixelFormats.Bgra32)
        {
            source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        }
        int stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        return (pixels, source.PixelWidth, source.PixelHeight);
    }

    static string Hash(byte[] pixels, int width, int height) =>
        $"{width}x{height}:{Convert.ToHexString(SHA256.HashData(pixels), 0, 16)}";

    static byte[] Encode(BitmapEncoder encoder, BitmapSource frame)
    {
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
