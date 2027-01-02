using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;
using QPortico.App;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Log;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ssh;
using QPortico.Ssh.Tests.OpenSsh;
using QPortico.Terminal.Engine;
using QPortico.Ui;
using QPortico.Ui.Secrets;
using QPortico.Ui.Session;
using QPortico.Ui.Terminal;

namespace QPortico.Launcher.Tests.Acceptance;

/// <summary>
/// The main window with the real SSH and terminal modules, connected to the system's SSH server on
/// loopback. The home folders on both sides are temporary. It uses only the window, the keyboard, the
/// mouse and the frame on the screen, so it runs against any implementation of the modules.
/// </summary>
internal sealed class RealWindow : IAsyncDisposable
{
    private readonly string _folder;
    private readonly OpenSshHost _host;
    private readonly RecentLog _recent = new();
    private readonly SecretNames _names = new();
    private readonly LogHub _logs;
    private readonly Workers _workers;
    private readonly LogFile _file;
    private MainController? _controller;

    private RealWindow(string folder, OpenSshHost host)
    {
        _folder = folder;
        _host = host;
        _file = new LogFile(Path.Combine(Settings, "logs"), OsTraits.Current);
        _logs = new LogHub(TextWriter.Null, LogLevel.Warning, _recent, _file, _names);
        _workers = new Workers(_logs.CreateLogger<Workers>());
    }

    /// <summary>Opens the window. After a failure the caller disposes this object.</summary>
    private void Show()
    {
        var activity = new UiActivity();
        Window = new MainWindow(OsTraits.Current, activity, _logs);
        _controller = new MainController(
            Window,
            new AppServices(
                _workers,
                new AvaloniaUiDispatcher(activity),
                activity,
                new SettingsLocation(Settings, SettingsMode.Requested),
                new SettingsStore(Settings, OsTraits.Current, _logs.CreateLogger<SettingsStore>()),
                new HostStore(Settings, OsTraits.Current, _logs.CreateLogger<HostStore>(), _names),
                new RecentStore(
                    Settings,
                    OsTraits.Current,
                    _logs.CreateLogger<RecentStore>(),
                    _names
                ),
                _recent,
                _file,
                _logs,
                _names,
                new SessionServices(
                    new PatientConnector(
                        new SshConnector(_logs.CreateLogger<SshConnector>(), _workers)
                    ),
                    new EngineEmulatorFactory(),
                    Path.Combine(_folder, "home"),
                    Environment.UserName,
                    new Dictionary<string, string>()
                ),
                OsTraits.Current
            )
        );
        Window.Show();
    }

    /// <summary>The window; null only while it could not be created.</summary>
    internal MainWindow Window { get; private set; } = null!;

    /// <summary>The tasks behind it.</summary>
    internal Workers Workers => _workers;

    internal string Settings => Path.Combine(_folder, "settings");

    internal string KnownHosts => Path.Combine(_folder, "home", ".ssh", "known_hosts");

    /// <summary>The host as it stands in <see cref="KnownHosts"/>.</summary>
    internal string HostName => $"[127.0.0.1]:{_host.Port}";

    /// <summary>The home folder of the programs on the host.</summary>
    internal string Remote => _host.Home;

    internal TerminalControl Terminal => Tab.Terminal!;

    /// <summary>The frame on the screen.</summary>
    internal TerminalFrame? Frame => Terminal.Frame;

    private SessionView Tab => (SessionView)Window.SelectedSession!;

    /// <summary>Starts a server and opens the window; skips where there is no server.</summary>
    /// <param name="opened">Called at the end of the start; can throw.</param>
    internal static async Task<RealWindow> StartAsync(Action<RealWindow>? opened = null)
    {
        OpenSshHost.SkipWhereMissing();
        var folder = Directory.CreateTempSubdirectory("qportico-real-").FullName;
        OpenSshHost? host = null;
        RealWindow? real = null;
        try
        {
            var banner = Path.Combine(folder, "banner");
            await File.WriteAllTextAsync(banner, "Sample notice\n");
#pragma warning disable CA2000 // The window owns the host; without one the catch block disposes it.
            host = await OpenSshHost.StartAsync(
                Path.Combine(folder, "host"),
                $"Banner \"{banner}\""
            );
#pragma warning restore CA2000
            var ssh = Directory.CreateDirectory(Path.Combine(folder, "home", ".ssh")).FullName;
            File.Copy(host.KeyFile, Path.Combine(ssh, "id_ed25519"));
            real = new RealWindow(folder, host);
            real.Show();
            opened?.Invoke(real);
            return real;
        }
        catch
        {
            if (real is not null)
            {
                await real.DisposeAsync();
                throw;
            }
            if (host is not null)
            {
                await host.DisposeAsync();
            }
            Directory.Delete(folder, recursive: true);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            Window?.CloseNow();
            Assert.Empty(await _workers.CloseAsync(TestSettings.Bound));
        }
        finally
        {
            _workers.Dispose();
            _logs.Dispose();
            try
            {
                await _host.DisposeAsync();
            }
            finally
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
    }

    /// <summary>Opens a tab, as a destination on the command line does.</summary>
    internal void Open() => _controller!.Open(new Destination("127.0.0.1", null, _host.Port));

    /// <summary>Opens a tab for a host that the user's configuration names.</summary>
    /// <param name="alias">The name.</param>
    /// <param name="lines">More lines of its block.</param>
    internal async Task OpenAsync(string alias, params string[] lines)
    {
        string[] block = [$"Host {alias}", "Hostname 127.0.0.1", $"Port {_host.Port}", .. lines];
        await File.WriteAllLinesAsync(
            Path.Combine(_folder, "home", ".ssh", "config"),
            block,
            TestContext.Current.CancellationToken
        );
        _controller!.Open(new Destination(alias, null));
    }

    /// <summary>Opens a tab, trusts the host, unlocks the key and waits for the prompt.</summary>
    internal async Task LogInAsync()
    {
        Open();
        await AnswerAsync(UiText.ButtonTrust);
        await UnlockAsync(OpenSshHost.Passphrase);
        await PromptAsync();
    }

    /// <summary>Answers the question for the passphrase.</summary>
    internal async Task UnlockAsync(string passphrase)
    {
        await UntilAsync(
            () => FocusedField is { IsShown: false, IsEmpty: true },
            "a question for the passphrase"
        );
        Window.KeyTextInput(passphrase);
        Press(PhysicalKey.Enter);
    }

    /// <summary>Waits for a button and clicks it.</summary>
    internal async Task AnswerAsync(UiText button) =>
        (await ButtonAsync(button)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Waits for a button of a question or a message.</summary>
    internal async Task<Button> ButtonAsync(UiText button)
    {
        Button? found = null;
        await UntilAsync(
            () => (found = Buttons.FirstOrDefault(each => IsNamed(each, button))) is not null,
            $"the button {button}"
        );
        return found!;
    }

    /// <summary>Waits until the last line is an empty prompt.</summary>
    internal Task PromptAsync() => UntilAsync(() => IsAtPrompt, "a prompt");

    /// <summary>
    /// Types a line at the prompt, waits for its echo, then presses Enter. Without the echo a wait
    /// for the next prompt would see this one.
    /// </summary>
    internal async Task LineAsync(string text)
    {
        Terminal.Focus();
        Window.KeyTextInput(text);
        await UntilAsync(() => !IsAtPrompt, "the echo of " + text);
        Press(PhysicalKey.Enter);
    }

    internal void Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, held);
        Window.KeyReleaseQwerty(key, held);
    }

    /// <summary>Waits until the screen or a text of the tab contains a text.</summary>
    internal Task ShowsAsync(string text) =>
        UntilAsync(() => (Text + Around).Contains(text, Ordinal), text);

    internal Task UntilAsync(Func<bool> condition, string what) =>
        Wait.Until(
            () => Task.FromResult(condition()),
            () =>
                $"{what}. Around the terminal:\n{Around}\nScreen:\n{Text}\nLog:\n"
                + string.Join('\n', _recent.Snapshot()),
            () => AvaloniaHeadlessPlatform.ForceRenderTimerTick()
        );

    /// <summary>The rows of the screen.</summary>
    internal string Text
    {
        get
        {
            var text = new StringBuilder();
            for (var row = 0; Window.SelectedSession is not null && row < Frame?.Size.Rows; row++)
            {
                foreach (var cell in Frame.Row(row))
                {
                    text.Append(cell.Width == 0 ? "" : cell.Text ?? " ");
                }
                text.Append('\n');
            }
            return text.ToString();
        }
    }

    /// <summary>The texts of the tab outside the terminal: banner, message, question.</summary>
    private string Around =>
        Window.SelectedSession is null
            ? ""
            : string.Join(
                '\n',
                Tab.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(block => block.IsEffectivelyVisible)
                    .Select(block => block.Text)
            );

    private IEnumerable<Button> Buttons =>
        Tab.GetVisualDescendants().OfType<Button>().Where(each => each.IsEffectivelyVisible);

    private bool IsAtPrompt =>
        Text.TrimEnd().Split('\n')[^1].TrimEnd() == NeutralShell.Prompt.TrimEnd();

    private SecretField? FocusedField => Window.FocusManager?.GetFocusedElement() as SecretField;

    private const StringComparison Ordinal = StringComparison.Ordinal;

    private static bool IsNamed(Button button, UiText text) =>
        button.Content as string == Messages.Get(text)
        || (button.Content as TextBlock)?.Text == Mnemonics.Plain(Messages.Get(text));

    /// <summary>Gives a login the bound of the tests; a busy computer can miss the program's.</summary>
    private sealed class PatientConnector(ISshConnector connector) : ISshConnector
    {
        public Task<ISshConnection> ConnectAsync(
            SshTarget target,
            ISshQuestions questions,
            CancellationToken cancel
        ) =>
            connector.ConnectAsync(target with { Timeout = TestSettings.Bound }, questions, cancel);
    }
}
