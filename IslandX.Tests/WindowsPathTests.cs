using IslandX.Core;

namespace IslandX.Tests;

public class WindowsPathTests
{
    // The same answers as Path.GetFileName on Windows, on every system the tests run on.
    [Theory]
    [InlineData(@"C:\Games\valorant.exe", "valorant.exe")]
    [InlineData(@"C:/Games/valorant.exe", "valorant.exe")]
    [InlineData(@"\\server\share\app.exe", "app.exe")]
    [InlineData(@"C:valorant.exe", "valorant.exe")]
    [InlineData(@"C:\Games\", "")]
    [InlineData("valorant.exe", "valorant.exe")]
    [InlineData("Spotify", "Spotify")]
    [InlineData("", "")]
    public void FileName_ReadsWindowsPaths(string path, string expected)
    {
        Assert.Equal(expected, WindowsPath.FileName(path));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(Path.GetFileName(path), WindowsPath.FileName(path));
        }
    }
}
