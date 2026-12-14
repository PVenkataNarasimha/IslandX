namespace IslandX.Core;

/// <summary>A picture's pixels, top row first, 4 bytes each in blue, green, red, alpha order.</summary>
public sealed record BgraPixels(int Width, int Height, byte[] Pixels);

/// <summary>
/// Reads the clipboard's device-independent bitmap (CF_DIB: a BITMAPINFOHEADER or a later
/// header, then the pixels). Windows makes this format from any copied bitmap, so it is
/// the one picture format worth reading. The bytes come from another app: every size is checked.
/// </summary>
public static class ClipboardDib
{
    /// <summary>Bigger pictures (more pixels than an 8K screen) are skipped.</summary>
    public const long MaxPixels = 7680L * 4320;

    const int BI_RGB = 0, BI_BITFIELDS = 3;

    /// <summary>
    /// The pixels of an uncompressed 24- or 32-bit DIB, or null for anything else (other depths,
    /// compressed, cut short, too big). When no pixel has any alpha, which is how most apps fill
    /// the unused fourth byte, the picture is opaque.
    /// </summary>
    public static BgraPixels? ToBgra(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40)
        {
            return null;
        }
        int headerSize = Int(dib, 0), width = Int(dib, 4), height = Int(dib, 8);
        int bits = dib[14] | dib[15] << 8;
        int compression = Int(dib, 16), colorsUsed = Int(dib, 32);
        if (headerSize < 40 || headerSize > dib.Length || width <= 0 || height == 0 || height == int.MinValue
            || bits is not (24 or 32) || compression is not (BI_RGB or BI_BITFIELDS)
            || colorsUsed < 0 || colorsUsed > 256)
        {
            return null;
        }
        int rows = Math.Abs(height);
        if ((long)width * rows > MaxPixels)
        {
            return null;
        }
        long offset = headerSize + colorsUsed * 4L;
        if (compression == BI_BITFIELDS)
        {
            // The red, green and blue masks sit at byte 40 either way: just after a plain
            // 40-byte header, or inside a later (V4, V5) header.
            if (headerSize == 40)
            {
                offset += 12;
            }
            if (bits != 32 || dib.Length < 52
                || Int(dib, 40) != 0xFF0000 || Int(dib, 44) != 0xFF00 || Int(dib, 48) != 0xFF)
            {
                return null; // Only the usual 8-bits-a-channel layout.
            }
        }
        long stride = ((long)width * bits + 31) / 32 * 4;
        if (offset + stride * rows > dib.Length)
        {
            return null;
        }
        var pixels = new byte[(long)width * rows * 4];
        bool anyAlpha = false;
        for (int y = 0; y < rows; y++)
        {
            int source = height > 0 ? rows - 1 - y : y; // Positive height: the bottom row comes first.
            var row = dib.Slice((int)(offset + source * stride), (int)stride);
            int to = y * width * 4;
            if (bits == 32)
            {
                row[..(width * 4)].CopyTo(pixels.AsSpan(to));
                for (int x = 3; x < width * 4 && !anyAlpha; x += 4)
                {
                    anyAlpha = row[x] != 0;
                }
            }
            else
            {
                for (int x = 0; x < width; x++)
                {
                    pixels[to + x * 4] = row[x * 3];
                    pixels[to + x * 4 + 1] = row[x * 3 + 1];
                    pixels[to + x * 4 + 2] = row[x * 3 + 2];
                    pixels[to + x * 4 + 3] = 255;
                }
            }
        }
        if (bits == 32 && !anyAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }
        return new BgraPixels(width, rows, pixels);
    }

    static int Int(ReadOnlySpan<byte> b, int at) => b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24;
}
