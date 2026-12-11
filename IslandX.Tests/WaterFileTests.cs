using System.Text.Json;
using IslandX.Core;

namespace IslandX.Tests;

public class WaterFileTests
{
    // water.json is now written with IslandJson (atomically) but still read with the default options.
    [Fact]
    public void WrittenWithIslandJson_ReadsWithDefaults()
    {
        string path = Path.Combine(Path.GetTempPath(), $"islandx-water-{Guid.NewGuid():N}.json");
        try
        {
            var day = new WaterDay();
            day.Add(new DateOnly(2026, 12, 11), 3);
            IslandJson.WriteFile(path, day);
            var read = JsonSerializer.Deserialize<WaterDay>(File.ReadAllText(path))!;
            Assert.Equal(3, read.Today(new DateOnly(2026, 12, 11)));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
