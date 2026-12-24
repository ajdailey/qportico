using QPortico.Core.Config;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Config;

public sealed class SettingsLocationTests : IDisposable
{
    private readonly string _installation = Directory
        .CreateTempSubdirectory("qportico portable \u00e9 ")
        .FullName;

    public void Dispose() => Directory.Delete(_installation, recursive: true);

    [Fact]
    public void The_user_folder_is_the_default()
    {
        var location = Resolve(requested: null);

        Assert.Equal(SettingsMode.User, location.Mode);
        Assert.Equal(Path.Combine("home", ".config", "qportico"), location.Folder);
    }

    [Fact]
    public void The_marker_selects_the_installation_folder()
    {
        File.WriteAllText(Path.Combine(_installation, SettingsLocation.PortableMarker), "");

        var location = Resolve(requested: null);

        Assert.Equal(new SettingsLocation(_installation, SettingsMode.Portable), location);
    }

    [Fact]
    public void A_requested_folder_wins_over_the_marker()
    {
        File.WriteAllText(Path.Combine(_installation, SettingsLocation.PortableMarker), "");
        var requested = Path.Combine(_installation, "mine");

        var location = Resolve(requested);

        Assert.Equal(new SettingsLocation(requested, SettingsMode.Requested), location);
    }

    [Theory]
    [InlineData("/xdg", "/xdg")]
    [InlineData("relative", "home/.config")]
    [InlineData(null, "home/.config")]
    public void Linux_ignores_a_relative_xdg_folder(string? xdg, string root)
    {
        var folder = new LinuxTraits().UserSettings(name => xdg, "home");

        Assert.Equal(root + "/qportico", folder.Replace('\\', '/'));
    }

    [Theory]
    [InlineData("roaming", "roaming/QPortico")]
    [InlineData("", "home/AppData/Roaming/QPortico")]
    [InlineData(null, "home/AppData/Roaming/QPortico")]
    public void Windows_falls_back_when_appdata_is_not_set(string? appData, string expected)
    {
        var folder = new WindowsTraits().UserSettings(name => appData, "home");

        Assert.Equal(expected, folder.Replace('\\', '/'));
    }

    [Fact]
    public void Mac_uses_application_support()
    {
        var folder = new MacTraits().UserSettings(name => null, "home");

        Assert.Equal("home/Library/Application Support/QPortico", folder.Replace('\\', '/'));
    }

    private SettingsLocation Resolve(string? requested) =>
        SettingsLocation.Resolve(requested, _installation, new LinuxTraits(), name => null, "home");
}
