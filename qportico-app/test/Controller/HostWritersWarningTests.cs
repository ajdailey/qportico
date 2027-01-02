using QPortico.App.View;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>The warning about a file with the hosts that another account can write.</summary>
public sealed class HostWritersWarningTests : HostsScene
{
    [Theory]
    [InlineData(OtherWriters.Some, "Other accounts can change")]
    [InlineData(OtherWriters.ForeignOwner, "Other accounts can change")]
    [InlineData(null, "QPortico cannot tell whether other accounts")]
    public async Task The_warning_names_the_file_and_the_hosts_stay_usable(
        OtherWriters? writers,
        string text
    )
    {
        Os.Writers = writers;
        await Start();

        Assert.StartsWith(text, Panel.Content.Warning, StringComparison.Ordinal);
        Assert.Contains(HostsPath, Panel.Content.Warning!, StringComparison.Ordinal);
        Assert.Null(Panel.Content.Note);
        Assert.Equal(["Databases", "Main", "No group", "Gate"], Panel.Names);
        Panel.Choose("Main", HostAction.Connect);
        Assert.Equal("db.example", (await Connect()).Host);
    }

    [Fact]
    public async Task It_stays_for_a_safe_file_until_the_user_has_checked_and_comes_again()
    {
        await Start();
        Assert.Null(Panel.Content.Warning);

        Os.Writers = OtherWriters.Some;
        Panel.Activate();
        Until(() => Panel.Content.Warning is not null);

        Os.Writers = OtherWriters.None;
        Panel.Activate();
        Until(() => IsPast);
        Assert.Contains(HostsPath, Panel.Content.Warning!, StringComparison.Ordinal);
        Assert.Contains("Check the addresses", Panel.Content.Warning!, StringComparison.Ordinal);

        Panel.Choose(null, HostAction.Checked);
        Assert.Null(Panel.Content.Warning);

        Os.Writers = OtherWriters.Some;
        Panel.Activate();
        Until(() => Panel.Content.Warning is not null);
        Assert.False(IsPast);
    }

    [Fact]
    public async Task It_stays_after_a_save()
    {
        await Start();
        Os.Writers = OtherWriters.Some;
        Panel.Activate();
        Until(() => Panel.Content.Warning is not null);

        Os.Writers = OtherWriters.None;
        Panel.Choose("Gate", HostAction.Favorite);
        Until(() => List.Find(Gate.Id)!.IsFavorite && IsPast);

        Panel.Choose(null, HostAction.Checked);
        Assert.Null(Panel.Content.Warning);
    }

    /// <summary>Only the reading it was about is checked.</summary>
    [Fact]
    public async Task While_others_can_write_the_file_a_change_in_it_brings_it_back()
    {
        Os.Writers = OtherWriters.Some;
        await Start();
        var files = Directory.GetFiles(Services.Settings).Order().ToList();
        Panel.Choose(null, HostAction.Checked);
        Assert.Null(Panel.Content.Warning);
        Panel.Search("Gate");
        Panel.Search("");
        Assert.Null(Panel.Content.Warning);
        Assert.Equal(files, Directory.GetFiles(Services.Settings).Order());

        var text = File.ReadAllText(HostsPath);
        Assert.DoesNotContain("inding", text, StringComparison.Ordinal);
        File.WriteAllText(
            HostsPath,
            text.Replace("gate.example", "other.example", StringComparison.Ordinal)
        );
        Panel.Activate();

        Until(() => Panel.Content.Warning is not null);
    }

    /// <summary>Whether the text says that only this account can write the file now.</summary>
    private bool IsPast =>
        Panel.Content.Warning?.StartsWith(
            "Other accounts may have changed",
            StringComparison.Ordinal
        ) == true;

    /// <summary>An empty list and a search have a note of their own.</summary>
    [Fact]
    public async Task It_shows_beside_a_note()
    {
        Os.Writers = OtherWriters.Some;
        await Start();

        Panel.Search("nowhere");

        Assert.Equal("No host has these words.", Panel.Content.Note);
        Assert.NotNull(Panel.Content.Warning);
    }
}
