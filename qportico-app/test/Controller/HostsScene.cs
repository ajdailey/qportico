using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>The main window with the panel, over real files and a scripted host.</summary>
public abstract class HostsScene : IDisposable
{
    private protected static HostGroup Databases { get; } =
        new("aaaaaaaaaaaaaaaa", "Databases") { Settings = new HostSettings("admin", null) };
    private protected static SavedHost Main { get; } =
        new("1111111111111111", "Main", "db.example")
        {
            GroupId = Databases.Id,
            Settings = new HostSettings(null, 2222),
        };
    private protected static SavedHost Gate { get; } =
        new("2222222222222222", "Gate", "gate.example");

    private protected FakeMainView View { get; } = new();
    private protected Services Services { get; }

    /// <summary>Says who else can write <c>hosts.json</c>.</summary>
    private protected WritersTraits Os { get; } = new();

    private protected HostsScene() => Services = new Services(hostsOs: Os);

    private protected FakeHostsView Panel => View.HostsPanel;

    private protected HostList List => Services.App.Hosts.Current.List;

    public void Dispose()
    {
        View.CloseNow();
        Services.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected string HostsPath => Path.Combine(Services.Settings, HostStore.FileName);

    private protected string RecentPath => Path.Combine(Services.Settings, RecentStore.FileName);

    private protected MainController Create() => new(View, Services.App);

    private protected async Task<MainController> Start()
    {
        await Services.App.Hosts.UpdateAsync(_ => new HostList([Databases], [Main, Gate]));
        return Create();
    }

    /// <summary>Lets the next attempt log in.</summary>
    private protected async Task<SshTarget> Connect()
    {
        await Task.Run(Services.Ssh.NextConnection);
        return Services.Ssh.Target!;
    }

    private protected void Until(Func<bool> condition) => Services.Ui.RunUntil(condition);
}
