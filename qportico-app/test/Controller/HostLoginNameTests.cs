using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Tests.Controller;

/// <summary>Names of the form <c>user:password@host</c>, which nothing saves, shows or logs.</summary>
public sealed class HostLoginNameTests : HostsScene
{
    private const string _name = "me:flagword@river";

    [Theory]
    [InlineData("Gate", HostAction.Edit)]
    [InlineData("Databases", HostAction.Edit)]
    [InlineData(null, HostAction.NewHost)]
    [InlineData(null, HostAction.NewGroup)]
    public async Task The_edit_window_refuses_one_and_says_why(string? row, HostAction action)
    {
        await Start();
        var before = File.ReadAllText(HostsPath);
        Panel.Choose(row, action);

        Panel.Window!.Submit(new HostEditForm(_name, "river", "", ""));

        Assert.Equal(Messages.Get(UiText.HostNameLikeLogin), Panel.Window.Error);
        Assert.Equal(HostFlaws.Name, Panel.Window.Marked);
        Assert.False(Panel.Window.IsSaving);
        await Services.App.Workers.CloseAsync(TestSettings.Bound);
        Assert.Equal(before, File.ReadAllText(HostsPath));
        Assert.DoesNotContain("flagword", Shown, StringComparison.Ordinal);
    }

    /// <summary>An editor put them there.</summary>
    [Fact]
    public void One_in_the_file_does_not_show_and_does_not_connect_until_it_is_replaced()
    {
        Directory.CreateDirectory(Services.Settings);
        File.WriteAllText(
            HostsPath,
            $$"""
            {"version":1,
             "groups":[{"id":"aaaaaaaaaaaaaaaa","name":"{{_name}}"}],
             "hosts":[
              {"id":"1111111111111111","kind":"ssh","name":"{{_name}}","address":"river"},
              {"id":"2222222222222222","kind":"ssh","name":"Gate","address":"gate.example",
               "group":"aaaaaaaaaaaaaaaa"}]}
            """
        );
        Services.App.Hosts.Load();
        Create();
        Assert.DoesNotContain("flagword", Shown, StringComparison.Ordinal);

        var key = Panel
            .Content.Items.Single(item =>
                item.Kind == HostItemKind.Host && item.Name == "(no name)"
            )
            .Key;
        Panel.ChooseKey(key, HostAction.Connect);

        Assert.Empty(View.Sessions);
        var window = Panel.Window!;
        Assert.Equal("", window.Form.Name);
        Assert.Equal(Messages.Get(UiText.HostNameRemoved), window.Error);
        Assert.DoesNotContain("flagword", window.Options.Title, StringComparison.Ordinal);

        window.Submit(window.Form with { Name = "River" });
        Until(() => window.IsClosed);
        Assert.Equal("River", List.Find("1111111111111111")!.Name);
        Panel.Choose("(no name)", HostAction.Edit);
        Panel.Window!.Submit(Panel.Window.Form with { Name = "Web" });
        Until(() => Panel.Window.IsClosed);

        Assert.DoesNotContain("flagword", File.ReadAllText(HostsPath), StringComparison.Ordinal);
        Assert.Equal(HostFlaws.None, List.FlawsOf(List.Find("2222222222222222")!));
        Assert.DoesNotContain("flagword", Shown, StringComparison.Ordinal);
    }

    /// <summary>Everything the panel and the log have.</summary>
    private string Shown =>
        string.Join(
            '\n',
            Panel
                .Content.Items.SelectMany(item => new[] { item.Name, item.Detail, item.Spoken })
                .Concat(Services.App.Recent.Snapshot())
        );
}
