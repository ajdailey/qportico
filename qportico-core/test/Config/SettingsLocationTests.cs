using QPortico.Core.Config;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Config;

public sealed class SettingsLocationTests : IDisposable
{
    private readonly string _installation = Directory
        .CreateTempSubdirectory("qportico portable \u00e9 ")
        .FullName;

    private readonly string _home = Path.GetFullPath("home");

    public void Dispose() => Directory.Delete(_installation, recursive: true);

    [Fact]
    public void The_user_folder_is_the_default()
    {
        var location = Resolve(requested: null);

        Assert.Equal(SettingsMode.User, location.Mode);
        Assert.Equal(Path.Combine(_home, ".config", "qportico"), location.Folder);
    }

    [Theory]
    [InlineData("")]
    [InlineData("home")]
    public void An_unknown_home_folder_does_not_become_the_current_folder(string home) =>
        Assert.Throws<DirectoryNotFoundException>(() => Resolve(requested: null, home));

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

    [Fact]
    public void A_requested_file_is_refused()
    {
        var file = Path.Combine(_installation, "file");
        File.WriteAllText(file, "");

        Assert.Throws<IOException>(() => Resolve(file));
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
    [InlineData("roaming", "home/AppData/Roaming/QPortico")]
    [InlineData("", "home/AppData/Roaming/QPortico")]
    [InlineData(null, "home/AppData/Roaming/QPortico")]
    public void Windows_falls_back_when_appdata_is_no_full_path(string? appData, string expected)
    {
        var folder = new WindowsTraits().UserSettings(name => appData, "home");

        Assert.Equal(expected, folder.Replace('\\', '/'));
    }

    [Fact]
    public void Windows_uses_appdata()
    {
        var appData = Path.GetFullPath("roaming");

        Assert.Equal(
            Path.Combine(appData, "QPortico"),
            new WindowsTraits().UserSettings(name => appData, "home")
        );
    }

    [Fact]
    public void Mac_uses_application_support()
    {
        var folder = new MacTraits().UserSettings(name => null, "home");

        Assert.Equal("home/Library/Application Support/QPortico", folder.Replace('\\', '/'));
    }

    private SettingsLocation Resolve(string? requested, string? home = null) =>
        SettingsLocation.Resolve(
            requested,
            _installation,
            new LinuxTraits(),
            name => null,
            home ?? _home
        );

    [Fact]
    public void The_computer_has_its_own_ssh_folder() =>
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? Environment.ExpandEnvironmentVariables(@"%ProgramData%\ssh")
                : "/etc/ssh",
            OsTraits.Current.ComputerSshFolder
        );
}
