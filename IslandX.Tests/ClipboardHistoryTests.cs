using System.Text.Json;
using IslandX.Core;

namespace IslandX.Tests;

public class ClipboardHistoryTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    static ClipPicture Picture(string hash, int width = 40, int height = 30) => new([1, 2, 3], width, height, hash);

    static string Name(ClipboardItem i) => i.Kind switch
    {
        ClipKind.Picture => "pic:" + i.Picture!.Hash,
        ClipKind.Files => "files:" + string.Join("|", i.Files),
        _ => i.Text,
    };

    static ClipboardItem Find(ClipboardHistory h, string name) => h.Items.Single(i => Name(i) == name);

    [Fact]
    public void Dedupes_PerKind()
    {
        var h = new ClipboardHistory();
        Assert.True(h.Add("a.txt", T0));
        Assert.True(h.AddFiles([@"C:\a.txt"], T0));
        Assert.True(h.AddPicture(Picture("p1"), T0));
        Assert.Equal(3, h.Items.Count); // Same words in three kinds are three copies.

        Assert.True(h.AddFiles([@"c:\A.TXT"], T0.AddMinutes(1))); // Paths: case ignored, as Windows does.
        Assert.True(h.AddPicture(Picture("p1"), T0.AddMinutes(2)));
        Assert.Equal(["pic:p1", @"files:c:\A.TXT", "a.txt"], h.Items.Select(Name));

        Assert.True(h.AddFiles([@"C:\b", @"C:\a.txt"], T0)); // Another set, or order, is another copy.
        Assert.Equal(4, h.Items.Count);
    }

    [Fact]
    public void IgnoresEmptyCopies()
    {
        var h = new ClipboardHistory();
        Assert.False(h.AddFiles(null, T0));
        Assert.False(h.AddFiles(["", "  "], T0));
        Assert.False(h.AddPicture(null, T0));
        Assert.False(h.AddPicture(new ClipPicture([], 10, 10, "x"), T0));
        Assert.Empty(h.Items);
        h.AddFiles(Enumerable.Range(0, 5000).Select(i => $@"C:\f{i}"), T0);
        Assert.Equal(ClipboardHistory.MaxFiles, h.Items[0].Files.Count);
    }

    [Fact]
    public void KeepsFewPictures_OldestFirstOut()
    {
        var h = new ClipboardHistory();
        h.Add("text", T0);
        for (int i = 0; i < ClipboardHistory.MaxPictures + 3; i++)
        {
            h.AddPicture(Picture($"p{i}"), T0.AddMinutes(i));
        }
        var pictures = h.Items.Where(i => i.Kind == ClipKind.Picture).Select(Name).ToList();
        Assert.Equal(ClipboardHistory.MaxPictures, pictures.Count);
        Assert.Equal($"pic:p{ClipboardHistory.MaxPictures + 2}", pictures[0]);
        Assert.DoesNotContain("pic:p0", pictures);
        Assert.Contains("text", h.Items.Select(Name)); // Older text isn't pushed out by pictures.
        Assert.Equal("p3", h.FindPicture("p3")?.Hash);
        Assert.Null(h.FindPicture("p0"));
    }

    [Fact]
    public void Pinned_StayFirst_AndDontCountTowardTheLimit()
    {
        var h = new ClipboardHistory();
        h.Add("keep", T0);
        h.AddPicture(Picture("shot"), T0);
        Assert.True(h.Pin(Find(h, "keep")));
        Assert.True(h.Pin(Find(h, "pic:shot")));
        for (int i = 0; i < 40; i++)
        {
            h.Add($"x{i}", T0.AddMinutes(i));
            h.AddPicture(Picture($"p{i}"), T0.AddMinutes(i));
        }
        Assert.Equal(["pic:shot", "keep"], h.Items.Take(2).Select(Name)); // Last pinned on top.
        Assert.Equal(ClipboardHistory.MaxItems + 2, h.Items.Count);
        Assert.Equal(ClipboardHistory.MaxPictures + 1, h.Items.Count(i => i.Kind == ClipKind.Picture));

        Assert.False(h.Add("keep", T0.AddHours(2))); // Copying a pinned item again leaves it where it is.
        Assert.Equal(["pic:shot", "keep", "pic:p39"], h.Items.Take(3).Select(Name));
        Assert.Single(h.Items, i => Name(i) == "keep");
    }

    [Fact]
    public void Pins_AreCapped()
    {
        var h = new ClipboardHistory();
        for (int i = 0; i < ClipboardHistory.MaxPinned + 1; i++)
        {
            h.Add($"t{i}", T0);
        }
        for (int i = 0; i < ClipboardHistory.MaxPinned; i++)
        {
            Assert.True(h.Pin(Find(h, $"t{i}")));
        }
        Assert.False(h.CanPin);
        var last = Find(h, $"t{ClipboardHistory.MaxPinned}");
        Assert.False(h.Pin(last));
        Assert.False(last.Pinned);
        Assert.True(h.Unpin(Find(h, "t0")));
        Assert.True(h.Pin(last));
    }

    [Fact]
    public void Unpin_GoesBackByCopyTime()
    {
        var h = new ClipboardHistory();
        h.Add("old", T0);
        h.Add("mid", T0.AddMinutes(1));
        h.Add("new", T0.AddMinutes(2));
        var old = Find(h, "old");
        h.Pin(old);
        Assert.Equal(["old", "new", "mid"], h.Items.Select(Name));
        Assert.True(h.Unpin(old));
        Assert.False(old.Pinned);
        Assert.Equal(["new", "mid", "old"], h.Items.Select(Name));
        Assert.False(h.Unpin(old)); // Not pinned any more.
    }

    [Fact]
    public void ClearAll_KeepsPins_ClearForgetsEverything()
    {
        var h = new ClipboardHistory();
        h.Add("a", T0);
        h.Add("b", T0);
        h.Pin(Find(h, "a"));
        h.ClearUnpinned();
        Assert.Equal(["a"], h.Items.Select(Name));
        h.Remove(Find(h, "a"));
        Assert.Empty(h.Items);
        h.Add("c", T0);
        h.Pin(Find(h, "c"));
        h.Clear();
        Assert.Empty(h.Items);
        Assert.True(h.CanPin);
    }

    [Fact]
    public void SavedPins_HoldTextAndFilesOnly_AndComeBackInOrder()
    {
        var h = new ClipboardHistory();
        h.Add("secret-ish note", T0);
        h.AddFiles([@"C:\Docs\report.pdf", @"C:\Docs\Photos\"], T0.AddMinutes(1));
        h.AddPicture(Picture("shot"), T0);
        h.Add("not pinned", T0);
        h.Pin(Find(h, "secret-ish note"));
        h.Pin(Find(h, @"files:C:\Docs\report.pdf|C:\Docs\Photos\"));
        h.Pin(Find(h, "pic:shot"));

        string json = JsonSerializer.Serialize(h.SavePins(), IslandJson.Options);
        Assert.DoesNotContain("not pinned", json);
        Assert.DoesNotContain("shot", json); // Pictures are never saved.

        var restored = new ClipboardHistory();
        restored.Add("secret-ish note", T0); // Already in the history: becomes the pin, not a second copy.
        restored.RestorePins(JsonSerializer.Deserialize<ClipPinsFile>(json, IslandJson.Options));
        Assert.Equal([@"files:C:\Docs\report.pdf|C:\Docs\Photos\", "secret-ish note"], restored.Items.Select(Name));
        Assert.All(restored.Items, i => Assert.True(i.Pinned));
        Assert.Equal(T0.AddMinutes(1), restored.Items[0].Copied);
    }

    [Fact]
    public void RestorePins_TrustsNothing()
    {
        var file = JsonSerializer.Deserialize<ClipPinsFile>(
            $$"""{"pins":[null,{},{"text":"  "},{"files":[]},{"files":[null,""]},{"text":"a"},{"text":"a"},{"text":"{{new string('z', ClipboardHistory.MaxLength + 5)}}"}]}""",
            IslandJson.Options);
        var h = new ClipboardHistory();
        h.RestorePins(file);
        Assert.Equal(2, h.Items.Count);
        Assert.Equal(ClipboardHistory.MaxLength, h.Items[1].Text.Length);
        h.RestorePins(null);

        var many = new ClipPinsFile { Pins = [.. Enumerable.Range(0, 30).Select(i => new SavedClip { Text = $"t{i}" })] };
        var full = new ClipboardHistory();
        full.RestorePins(many);
        Assert.Equal(ClipboardHistory.MaxPinned, full.Items.Count);
    }

    [Theory]
    [InlineData(@"C:\Docs\report.pdf", "report.pdf")]
    [InlineData(@"C:\Docs\Photos\", "Photos")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"\\server\share\a.txt", "a.txt")]
    public void FileName(string path, string expected) => Assert.Equal(expected, ClipboardHistory.FileName(path));

    [Fact]
    public void Labels()
    {
        var h = new ClipboardHistory();
        h.AddFiles([@"C:\a\report.pdf", @"C:\a\b.png", @"C:\a\c"], T0);
        Assert.Equal("report.pdf + 2 more", h.Items[0].Label);
        h.AddFiles([@"C:\a\report.pdf"], T0);
        Assert.Equal("report.pdf", h.Items[0].Label);
        h.AddPicture(Picture("p", 1600, 900), T0);
        Assert.Equal("Picture · 1600 × 900", h.Items[0].Label);
        h.Add("two\r\nlines", T0);
        Assert.Equal("two lines", h.Items[0].Label);
    }
}

public class ClipboardDibTests
{
    static byte[] Dib(int width, int height, int bits, int compression = 0, int headerSize = 40, bool masks = false, Func<int, int, byte[]>? pixel = null)
    {
        int stride = (width * bits + 31) / 32 * 4;
        int rows = Math.Abs(height);
        var bytes = new List<byte>();
        void Int(int v) => bytes.AddRange(BitConverter.GetBytes(v));
        Int(headerSize); Int(width); Int(height);
        bytes.AddRange(BitConverter.GetBytes((short)1)); bytes.AddRange(BitConverter.GetBytes((short)bits));
        Int(compression); Int(stride * rows); Int(0); Int(0); Int(0); Int(0);
        if (masks)
        {
            Int(0xFF0000); Int(0xFF00); Int(0xFF);
        }
        while (bytes.Count < headerSize + (masks && headerSize == 40 ? 12 : 0))
        {
            bytes.Add(0);
        }
        for (int r = 0; r < rows; r++)
        {
            var row = new byte[stride];
            for (int x = 0; x < width; x++)
            {
                pixel?.Invoke(x, r).CopyTo(row, x * bits / 8);
            }
            bytes.AddRange(row);
        }
        return [.. bytes];
    }

    [Fact]
    public void Reads24Bit_BottomUp_WithPaddedRows()
    {
        // Stored row 0 is the bottom one: blue there, red on the top row.
        var dib = Dib(3, 2, 24, pixel: (_, r) => r == 0 ? [255, 0, 0] : [0, 0, 255]);
        var p = ClipboardDib.ToBgra(dib)!;
        Assert.Equal((3, 2), (p.Width, p.Height));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, p.Pixels[..4]); // Top-left: red, opaque.
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, p.Pixels[^4..]); // Bottom-right: blue.
    }

    [Fact]
    public void Reads32Bit_TopDown_NoAlphaMeansOpaque()
    {
        var p = ClipboardDib.ToBgra(Dib(2, -2, 32, pixel: (x, r) => [(byte)(x + r * 2), 0, 0, 0]))!;
        Assert.Equal(new byte[] { 0, 0, 0, 255, 1, 0, 0, 255, 2, 0, 0, 255, 3, 0, 0, 255 }, p.Pixels);
    }

    [Fact]
    public void Keeps32BitAlpha_AndReadsBitfields()
    {
        var p = ClipboardDib.ToBgra(Dib(1, 1, 32, compression: 3, masks: true, pixel: (_, _) => [9, 8, 7, 128]))!;
        Assert.Equal(new byte[] { 9, 8, 7, 128 }, p.Pixels);
        var v5 = ClipboardDib.ToBgra(Dib(1, 1, 32, compression: 3, headerSize: 124, masks: true, pixel: (_, _) => [1, 2, 3, 0]))!;
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, v5.Pixels);
    }

    [Fact]
    public void RejectsWhatItCantRead()
    {
        Assert.Null(ClipboardDib.ToBgra(new byte[10]));
        Assert.Null(ClipboardDib.ToBgra(Dib(4, 4, 8))); // Palette pictures.
        Assert.Null(ClipboardDib.ToBgra(Dib(4, 4, 24, compression: 1))); // Compressed.
        Assert.Null(ClipboardDib.ToBgra(Dib(4, 4, 24)[..60])); // Cut short.
        Assert.Null(ClipboardDib.ToBgra(Dib(0, 4, 24)));
        var huge = Dib(1, 1, 32);
        BitConverter.GetBytes(100_000).CopyTo(huge, 4);
        BitConverter.GetBytes(100_000).CopyTo(huge, 8);
        Assert.Null(ClipboardDib.ToBgra(huge)); // Claims more pixels than it has, and too many.
    }
}
