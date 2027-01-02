using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Config;
using QPortico.Core.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Config;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_missing_file_gives_the_defaults_and_is_not_created()
    {
        Assert.Equal(new Settings(), Create().Load());
        Assert.Empty(Directory.GetFiles(_folder.Path));
    }

    [Fact]
    public async Task Changes_survive_a_restart_and_unknown_keys_stay()
    {
        Write("version=1\n# note\nfuture.key=a=b\n");
        var store = Create();
        store.Load();

        Assert.True(
            await store.UpdateAsync(_ => new Settings(ThemeMode.Light, DebugLogFile: true))
        );

        Assert.Equal(new Settings(ThemeMode.Light, DebugLogFile: true), Create().Load());
        Assert.Contains("future.key=a=b\n", Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_that_does_not_parse_gives_that_default_only()
    {
        Write("version=1\nui.theme=purple\nlog.file=true\n");

        Assert.Equal(new Settings(ThemeMode.System, DebugLogFile: true), Create().Load());
    }

    [Fact]
    public async Task Allowed_commands_survive_a_restart_as_hashes()
    {
        var allowed = default(CommandHashes).With("mock flagword", "a");

        Assert.True(
            await Create().UpdateAsync(settings => settings with { AllowedCommands = allowed })
        );

        Assert.True(Create().Load().AllowedCommands.Contains("mock flagword", "a"));
        Assert.DoesNotContain("flagword", Read(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_look_of_the_panel_with_the_hosts_survives_a_restart()
    {
        var look = new HostPanelSettings
        {
            IsShown = false,
            Width = 300,
            Closed = default(ClosedGroups).With(":recent", true).With("aaaaaaaaaaaaaaaa", true),
            KeepsRecent = false,
        };

        Assert.True(await Create().UpdateAsync(settings => settings with { Hosts = look }));

        Assert.Equal(look, Create().Load().Hosts);
    }

    [Theory]
    [InlineData("hosts.width=179")]
    [InlineData("hosts.width=481")]
    [InlineData("hosts.closed=:none,:other")]
    [InlineData("hosts.closed=a b")]
    public void A_damaged_look_of_the_panel_gives_the_default(string line)
    {
        Write($"version=1\n{line}\nhosts.panel=false\n");

        Assert.Equal(new HostPanelSettings { IsShown = false }, Create().Load().Hosts);
    }

    [Fact]
    public async Task The_left_Option_key_types_until_the_file_says_Alt()
    {
        Assert.False(Create().Load().LeftOptionAsAlt);
        Assert.True(
            await Create().UpdateAsync(settings => settings with { LeftOptionAsAlt = true })
        );

        Assert.Contains("keys.option.alt=true\n", Read(), StringComparison.Ordinal);
        Assert.True(Create().Load().LeftOptionAsAlt);
    }

    [Theory]
    [InlineData("mock")]
    [InlineData("0123456789ABCDEF")]
    [InlineData(",")]
    public void Damaged_approvals_count_as_none(string text)
    {
        Write($"version=1\nlog.file=true\ncommands.allowed={text}\nconfig.allowed={text}\n");

        Assert.Equal(new Settings(DebugLogFile: true), Create().Load());
    }

    /// <summary>Another account could allow its own command there. The other settings do no harm.</summary>
    [Theory]
    [InlineData(OtherWriters.Some)]
    [InlineData(OtherWriters.ForeignOwner)]
    [InlineData(null)]
    public async Task Approvals_in_a_file_that_others_can_write_count_as_none(OtherWriters? writers)
    {
        var allowed = default(CommandHashes).With("mock", "a");
        var routes = default(RouteHashes).With(new string('A', 64));
        await Create()
            .UpdateAsync(settings =>
                settings with
                {
                    AllowedCommands = allowed,
                    AllowedRoutes = routes,
                    DebugLogFile = true,
                }
            );
        Assert.Equal(
            (allowed, routes),
            (Create().Load().AllowedCommands, Create().Load().AllowedRoutes)
        );
        var store = new SettingsStore(_folder.Path, new SharedTraits(writers), NullLogger.Instance);

        Assert.Equal(new Settings(DebugLogFile: true), store.Load());

        // The next save makes the file the user's own, so what it held must not come back.
        Assert.True(await store.UpdateAsync(settings => settings));
        Assert.Equal(default, Create().Load().AllowedCommands);
        Assert.Equal(default, Create().Load().AllowedRoutes);
    }

    /// <summary>A file with these writers; null for a system that cannot tell.</summary>
    private sealed class SharedTraits(OtherWriters? writers) : PassThroughTraits
    {
        public override OtherWriters WritersOf(FileStream file) =>
            writers ?? throw new IOException("mock");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(72)]
    [InlineData(0)]
    public async Task Font_and_colors_survive_a_restart(int points)
    {
        var settings = new Settings(
            Colors: "paper",
            Font: new FontSettings("Some Mono", points, points)
        );

        Assert.True(await Create().UpdateAsync(_ => settings));

        Assert.Equal(settings, Create().Load());
    }

    [Theory]
    [InlineData("3")]
    [InlineData("73")]
    [InlineData("-5")]
    [InlineData("big")]
    public void A_font_size_or_color_scheme_that_is_not_one_is_ignored(string value)
    {
        Write($"version=1\nfont.size={value}\nfont.zoom={value}\nview.colors={value}\n");

        Assert.Equal(new Settings(), Create().Load());
    }

    /// <summary>The limits themselves are allowed.</summary>
    [Theory]
    [InlineData(8, 5)]
    [InlineData(1024, 300)]
    public async Task Tunnel_limits_survive_a_restart(int connections, int seconds)
    {
        var settings = new Settings { Tunnel = new TunnelSettings(connections, seconds) };

        Assert.True(await Create().UpdateAsync(_ => settings));

        Assert.Equal(settings, Create().Load());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("view.pictures=true\n", true)]
    [InlineData("view.pictures=false\n", false)]
    [InlineData("view.pictures=maybe\n", true)]
    public async Task Pictures_show_unless_the_file_turns_them_off(string line, bool shown)
    {
        Write($"version=1\n{line}");
        Assert.Equal(shown, Create().Load().Pictures);

        Assert.True(await Create().UpdateAsync(old => old with { Pictures = !shown }));
        Assert.Equal(!shown, Create().Load().Pictures);
    }

    [Theory]
    [InlineData("7", "4")]
    [InlineData("1025", "301")]
    [InlineData("0", "0")]
    [InlineData("-1", "-1")]
    [InlineData("many", "")]
    [InlineData("99999999999", "99999999999")]
    public void A_tunnel_limit_out_of_bounds_gives_the_default(string connections, string seconds)
    {
        Write($"version=1\ntunnel.connections={connections}\ntunnel.socks.seconds={seconds}\n");

        Assert.Equal(new TunnelSettings(256, 30), Create().Load().Tunnel);
    }

    /// <summary>The defaults of the settings and of the SSH contract are the same.</summary>
    [Fact]
    public void The_default_tunnel_limits_are_those_of_a_target() =>
        Assert.Equal(new SshTunnelLimits(), new TunnelSettings().ToLimits());

    [Theory]
    [InlineData("version=2\nui.theme=dark\n")]
    [InlineData("ui.theme=dark\n")]
    [InlineData("version=1\nnot a setting\n")]
    public async Task An_invalid_file_gives_the_defaults_and_the_next_save_keeps_a_copy(string text)
    {
        Write(text);
        var store = Create();

        Assert.Equal(new Settings(), store.Load());
        Assert.True(await store.UpdateAsync(settings => settings with { Theme = ThemeMode.Light }));

        Assert.Equal(text, File.ReadAllText(Assert.Single(Aside())));
        Assert.Equal(ThemeMode.Light, Create().Load().Theme);
    }

    /// <summary>The earlier copy has what the user had before, so it stays.</summary>
    [Fact]
    public async Task Each_invalid_file_is_kept_under_its_own_name()
    {
        string[] texts = ["not a setting", "version=1\nneither\n"];
        foreach (var text in texts)
        {
            Write(text);
            Assert.True(await Create().UpdateAsync(settings => settings));
        }

        Assert.Equal(texts.Order(), Aside().Select(File.ReadAllText).Order());
    }

    [Theory]
    [InlineData("2", true)]
    [InlineData("10", true)]
    [InlineData("0", false)]
    [InlineData("1.5", false)]
    [InlineData("", false)]
    public void Only_a_later_version_counts_as_newer(string version, bool newer)
    {
        Write($"version={version}\n");
        var store = Create();

        store.Load();

        Assert.Equal(newer, store.IsNewer);
    }

    /// <summary>A direction mark would turn the text that names the font.</summary>
    [Theory]
    [InlineData("Mock\u202EMono")]
    [InlineData("Mock\u200BMono")]
    [InlineData("Mock\u2028Mono")]
    public void A_font_family_with_hidden_characters_is_ignored(string family)
    {
        Write($"version=1\nfont.family={family}\n");

        Assert.Null(Create().Load().Font.Family);
    }

    [Fact]
    public async Task An_invalid_file_the_user_deletes_does_not_block_later_saves()
    {
        Write("not a setting");
        var store = Create();
        store.Load();
        File.Delete(_folder.File(SettingsStore.FileName));

        Assert.True(await store.UpdateAsync(settings => settings with { Theme = ThemeMode.Light }));

        Assert.Equal(ThemeMode.Light, Create().Load().Theme);
    }

    [Fact]
    public void A_file_over_the_limit_gives_the_defaults()
    {
        Write("version=1\nui.theme=dark\n#" + new string('x', 1024 * 1024));

        Assert.Equal(new Settings(), Create().Load());
    }

    [Fact]
    public void A_file_without_an_end_is_not_read_to_one()
    {
        Assert.SkipUnless(File.Exists("/dev/zero"), "Only Unix has such a file");
        File.CreateSymbolicLink(_folder.File(SettingsStore.FileName), "/dev/zero");

        Assert.Equal(new Settings(), Create().Load());
    }

    [Fact]
    public async Task An_invalid_file_deleted_with_its_folder_does_not_block_later_saves()
    {
        var folder = Directory.CreateDirectory(_folder.File("own")).FullName;
        File.WriteAllText(Path.Combine(folder, SettingsStore.FileName), "not a setting");
        var store = new SettingsStore(folder, OsTraits.Current, NullLogger.Instance);
        store.Load();
        Directory.Delete(folder, recursive: true);

        Assert.True(await store.UpdateAsync(settings => settings with { Theme = ThemeMode.Light }));
    }

    /// <summary>The file has one setting in a line.</summary>
    [Fact]
    public void A_font_family_is_a_name_in_one_line()
    {
        Assert.True(FontSettings.IsFamily("Mock Mono"));
        Assert.True(FontSettings.IsFamily(new string('m', FontSettings.FamilyLength)));
        foreach (
            var refused in new[]
            {
                "",
                "Mock\nlog.file=true",
                "Mock\rMono",
                "Mock\0",
                "file:///mock.ttf#Mono",
                new string('m', FontSettings.FamilyLength + 1),
            }
        )
        {
            Assert.False(FontSettings.IsFamily(refused));
        }
    }

    [Fact]
    public async Task The_icon_in_the_previews_is_off_until_it_is_set()
    {
        var store = Create();
        Assert.False(store.Load().PreviewIcon);

        Assert.True(await store.UpdateAsync(settings => settings with { PreviewIcon = true }));

        Assert.Contains(
            "taskbar.icon-only=true",
            File.ReadAllText(_folder.File(SettingsStore.FileName))
        );
        Assert.True(Create().Load().PreviewIcon);
    }

    [Fact]
    public void A_font_family_that_names_an_address_is_ignored()
    {
        Write("version=1\nfont.family=file:///home/me/font.ttf#Mono\n");

        Assert.Null(Create().Load().Font.Family);
    }

    [Fact]
    public void A_refused_value_is_cut_in_the_log()
    {
        Write("version=1\nui.theme=" + new string('x', 10_000) + "\n");
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("logs"), OsTraits.Current);
        using var logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file, new());

        new SettingsStore(_folder.Path, OsTraits.Current, logs.CreateLogger("test")).Load();

        var record = Assert.Single(recent.Snapshot());
        Assert.Contains(
            "ui.theme=" + new string('x', 100) + " ",
            $"{record}",
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A_failed_save_reports_false_and_the_change_applies()
    {
        var file = _folder.File("occupied");
        File.WriteAllText(file, "");
        var store = new SettingsStore(file, OsTraits.Current, NullLogger.Instance);

        Assert.False(await store.UpdateAsync(settings => settings with { Theme = ThemeMode.Dark }));
        Assert.Equal(ThemeMode.Dark, store.Current.Theme);
    }

    private SettingsStore Create() => new(_folder.Path, OsTraits.Current, NullLogger.Instance);

    private string[] Aside() =>
        Directory.GetFiles(_folder.Path, SettingsStore.FileName + ".*.invalid");

    private string Read() => File.ReadAllText(_folder.File(SettingsStore.FileName));

    private void Write(string text) =>
        File.WriteAllText(_folder.File(SettingsStore.FileName), text);
}
