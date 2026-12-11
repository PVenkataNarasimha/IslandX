using IslandX.Core;
using Xunit;

namespace IslandX.Tests;

public class UpdateIdentityTests
{
    [Fact]
    public void UpdateFullName_KeepsNameArchitectureAndPublisher_ChangesTheVersion() =>
        Assert.Equal("IslandX_0.20.0.0_x64__fqzd5k541yzg0",
            Releases.UpdateFullName("IslandX_0.19.0.0_x64__fqzd5k541yzg0", new Version(0, 20, 0)));

    [Fact]
    public void UpdateFullName_UsesFourVersionParts() =>
        Assert.Equal("IslandX_1.2.3.0_arm64__abc",
            Releases.UpdateFullName("IslandX_1.0.0.0_arm64__abc", new Version(1, 2, 3)));

    [Theory]
    [InlineData("")]
    [InlineData("IslandX")]
    [InlineData("IslandX_0.19.0.0_x64_fqzd5k541yzg0")] // A part missing.
    [InlineData("IslandX_notaversion_x64__fqzd5k541yzg0")]
    [InlineData("IslandX_0.19.0.0_x64__")] // No publisher id.
    public void UpdateFullName_RejectsOtherForms(string installed) =>
        Assert.Null(Releases.UpdateFullName(installed, new Version(0, 20, 0)));

    [Fact]
    public void DataDirectory_UsesAnAbsoluteOverride()
    {
        string folder = Path.Combine(Path.GetTempPath(), "islandx-test");
        Assert.Equal(folder, SettingsStore.DataDirectory(folder));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/folder")] // Would depend on the current folder: ignored.
    public void DataDirectory_OtherwiseTheUsersFolder(string? value) =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslandX"),
            SettingsStore.DataDirectory(value));
}
