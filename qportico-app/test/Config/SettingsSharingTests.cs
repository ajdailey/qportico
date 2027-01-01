using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Config;

/// <summary>Two programs, each with a store of its own, change one settings file.</summary>
public sealed class SettingsSharingTests : IDisposable
{
    private static readonly string _route = new('A', 64);

    private static readonly string _note = new('B', 16);

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Changes_of_both_programs_stay()
    {
        var (one, other) = (Started(), Started());

        Assert.True(await one.UpdateAsync(settings => settings with { Theme = ThemeMode.Dark }));
        Assert.True(await other.UpdateAsync(settings => settings with { Colors = "paper" }));

        Assert.Equal(new Settings(ThemeMode.Dark, Colors: "paper"), Started().Current);
        Assert.Equal(ThemeMode.Dark, other.Current.Theme);
    }

    /// <summary>
    /// What the user takes out of the file stays out when a program that read it before saves something else. Else a
    /// command would start again without a question.
    /// </summary>
    [Fact]
    public async Task An_approval_that_was_removed_does_not_come_back()
    {
        Assert.True(await Started().UpdateAsync(WithApprovals));
        var running = Started();
        Assert.True(Approvals(running.Current).All(each => each.Length > 0));
        var left = File.ReadAllLines(SettingsPath)
            .Where(line => !line.Contains("allowed", StringComparison.Ordinal))
            .Where(line => !line.StartsWith("config.seen", StringComparison.Ordinal));
        File.WriteAllLines(SettingsPath, left);

        Assert.True(await running.UpdateAsync(settings => settings with { Colors = "paper" }));

        Assert.Equal(["", "", ""], Approvals(Started().Current));
        Assert.Equal(["", "", ""], Approvals(running.Current));
    }

    /// <summary>One of two entries goes, and the other program then adds a third.</summary>
    [Fact]
    public async Task An_approval_that_is_added_brings_back_no_other()
    {
        var first = default(CommandHashes).With("first", "a");
        Assert.True(
            await Started().UpdateAsync(settings => settings with { AllowedCommands = first })
        );
        var running = Started();
        Assert.True(
            await Started().UpdateAsync(settings => settings with { AllowedCommands = default })
        );

        Assert.True(
            await running.UpdateAsync(settings =>
                settings with
                {
                    AllowedCommands = settings.AllowedCommands.With("second", "a"),
                }
            )
        );

        var allowed = Started().Current.AllowedCommands;
        Assert.False(allowed.Contains("first", "a"));
        Assert.True(allowed.Contains("second", "a"));
    }

    /// <summary>Nobody can tell whether the user took an approval out of it.</summary>
    [Fact]
    public async Task A_file_damaged_meanwhile_gives_no_approval_and_keeps_the_rest()
    {
        var running = Started();
        Assert.True(await running.UpdateAsync(WithApprovals));
        Assert.True(await running.UpdateAsync(settings => settings with { Colors = "paper" }));
        File.WriteAllText(SettingsPath, "not a setting");

        Assert.True(
            await running.UpdateAsync(settings => settings with { Theme = ThemeMode.Dark })
        );

        Assert.Equal(new Settings(ThemeMode.Dark, Colors: "paper"), Started().Current);
    }

    [Fact]
    public async Task A_change_that_could_not_be_saved_is_saved_with_the_next_one()
    {
        Assert.True(await Started().UpdateAsync(settings => settings));
        var running = new SettingsStore(
            _folder.Path,
            OsTraits.Current,
            NullLogger.Instance,
            TimeSpan.Zero
        );
        await using (
            OsTraits.Current.OpenExisting(
                _folder.File(SettingsStore.LockName),
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
        {
            Assert.False(
                await running.UpdateAsync(settings => settings with { Theme = ThemeMode.Dark })
            );
            Assert.Equal(ThemeMode.Dark, running.Current.Theme);
            Assert.Equal(ThemeMode.System, Started().Current.Theme);
        }

        Assert.True(await running.UpdateAsync(settings => settings with { Colors = "paper" }));

        Assert.Equal(new Settings(ThemeMode.Dark, Colors: "paper"), Started().Current);
    }

    [Fact]
    public void A_choice_of_the_font_leaves_what_it_does_not_change()
    {
        var saved = new FontSettings("Mock Serif", 20, 22);

        Assert.Equal(
            new FontSettings("Mock Mono", 20, 22),
            saved.Changed(new FontSettings(null, 11), new FontSettings("Mock Mono", 11))
        );
        Assert.Equal(
            new FontSettings("Mock Serif", 12),
            saved.Changed(new FontSettings(null, 11), new FontSettings(null, 12))
        );
    }

    [Fact]
    public void A_choice_of_a_tunnel_limit_leaves_the_other()
    {
        var saved = new TunnelSettings(100, 100);

        Assert.Equal(
            new TunnelSettings(9, 100),
            saved.Changed(new TunnelSettings(8, 5), new TunnelSettings(9, 5))
        );
    }

    private static Settings WithApprovals(Settings settings) =>
        settings with
        {
            AllowedCommands = default(CommandHashes).With("mock", "a"),
            AllowedRoutes = default(RouteHashes).With(_route),
            Seen = default(SeenHashes).With(_note),
        };

    private static string[] Approvals(Settings settings) =>
        [$"{settings.AllowedCommands}", $"{settings.AllowedRoutes}", $"{settings.Seen}"];

    private string SettingsPath => _folder.File(SettingsStore.FileName);

    private SettingsStore Started()
    {
        var store = new SettingsStore(_folder.Path, OsTraits.Current, NullLogger.Instance);
        store.Load();
        return store;
    }
}
