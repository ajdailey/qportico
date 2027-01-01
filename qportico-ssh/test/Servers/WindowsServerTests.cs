using System.Globalization;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Fixture;
using QPortico.Ssh.Tests.OpenSsh;

namespace QPortico.Ssh.Tests.Servers;

/// <summary>
/// Our client on the OpenSSH server of Windows. <c>windows-server.ps1</c> starts one and makes the folder that
/// <c>QPORTICO_WINDOWS_SSHD</c> names. Without it the tests skip.
/// </summary>
/// <remarks>
/// <see cref="A_server_that_hangs_up_ends_the_connection"/> ends every connection of the account, so the tests stay in
/// one class, which runs them one after the other.
/// </remarks>
public sealed class WindowsServerTests(ITestOutputHelper output) : IAsyncDisposable
{
    private const string _user = "qportico-test";

    private static readonly string? _server = Environment.GetEnvironmentVariable(
        "QPORTICO_WINDOWS_SSHD"
    );

    private readonly TemporaryFolder _folder = new();
    private readonly TestWorkers _workers = new(new TestLog());

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_password_and_a_key_log_in(bool hasKey)
    {
        var questions = await AskedAsync();

        await using var connection = await ConnectAsync(
            questions,
            hasKey ? new SshKeyFileCredential(PathOf("key")) : new SshPasswordCredential()
        );

        Assert.Equal(hasKey ? 0 : 1, questions.Asked.Count(each => each == "password 1"));
        Assert.Empty(connection.Protection.Weak);
        output.WriteLine($"{connection.Protection}");
        Assert.Equal("text\r\n", await connection.RunAsync("echo text"));
    }

    [Fact]
    public async Task A_command_of_cmd_reports_its_output_error_and_status()
    {
        await using var connection = await ConnectAsync();
        await using var command = await connection.StartCommandAsync(
            "echo %OS%& echo wrong>&2& exit 3",
            CancellationToken.None
        );

        var (text, error) = await command.ReadToEndAsync();

        Assert.Equal("Windows_NT\r\n", Encoding.ASCII.GetString(text));
        Assert.Equal("wrong\r\n", Encoding.ASCII.GetString(error));
        Assert.Equal(new ProgramExit(3), await ExitAsync(command));
    }

    [Fact]
    public async Task A_command_of_PowerShell_reports_its_output_error_and_status()
    {
        await using var connection = await ConnectAsync();
        await using var command = await connection.StartCommandAsync(
            PowerShell(
                "[Console]::Out.Write(40 + 2); [Console]::Error.Write('wrong'); [Environment]::Exit(3)"
            ),
            CancellationToken.None
        );

        var (text, error) = await command.ReadToEndAsync();

        Assert.Equal("42", Encoding.ASCII.GetString(text));
        Assert.Equal("wrong", Encoding.ASCII.GetString(error));
        Assert.Equal(new ProgramExit(3), await ExitAsync(command));
    }

    [Fact]
    public async Task Cmd_runs_in_a_terminal()
    {
        await using var connection = await ConnectAsync();
        await using var shell = await OpenAsync(connection);

        await ShowsAsync(shell, ">");
        await shell.WriteAsync("echo [%OS%]\r");
        await ShowsAsync(shell, "[Windows_NT]");
        await shell.WriteAsync("exit 3\r");

        await EndsAsync(shell);
    }

    /// <summary>The new size goes another way than what is typed, so PowerShell waits for it.</summary>
    [Fact]
    public async Task PowerShell_runs_in_a_terminal_and_learns_a_new_size()
    {
        await using var connection = await ConnectAsync(
            await AskedAsync(),
            target => target with { StartCommand = "powershell -NoProfile" },
            new SshPasswordCredential()
        );
        await using var shell = await OpenAsync(connection);

        // Enter that is typed before PowerShell reads keys can be another key to it.
        await ShowsAsync(shell, "PS ");
        await shell.WriteAsync("\"[$(40 + 2)]\"\r");
        await ShowsAsync(shell, "[42]");
        shell.Resize(new TerminalSize(132, 43));
        await shell.WriteAsync(
            "while ([Console]::WindowWidth -ne 132) { Start-Sleep -Milliseconds 50 }; \"[$(50 + 3)]\"\r"
        );
        await ShowsAsync(shell, "[53]");
        await shell.WriteAsync("exit 3\r");

        await EndsAsync(shell);
    }

    /// <summary>
    /// The server asks for new keys after 5 MB in one direction. In the second case we ask after 1 MB, which gives more
    /// new keys than the server asks for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task New_keys_lose_nothing_of_a_long_transfer(bool isOurs)
    {
        var renewed = 0;
        var log = new TestLog
        {
            Logged = line =>
                _ = line == "New keys are in use" ? Interlocked.Increment(ref renewed) : 0,
        };
        await using var connection = await new SshConnector(log, _workers.Workers)
        {
            NewKeys = isOurs
                ? () => new RekeyPolicy(TimeProvider.System) { MostBytes = 1_000_000 }
                : null,
        }.ConnectAsync(
            Target(new SshPasswordCredential()),
            await AskedAsync(),
            CancellationToken.None
        );
        // Not through PowerShell, whose input from this server stalls for every client.
        await using var echo = new EchoServer();
        await using var tunnel = await TunnelClient.OpenAsync(connection, "local", echo.Address);
        using var client = await TunnelClient.DialAsync(tunnel, "local", echo.Address);

        await LongTransfer.RunAsync(client);

        output.WriteLine($"New keys: {renewed}");
        var mostOfServer = 2 * LongTransfer.Megabytes / 5;
        Assert.InRange(renewed, isOurs ? mostOfServer + 1 : 3, int.MaxValue);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("remote")]
    [InlineData("proxy")]
    public async Task Each_tunnel_carries_both_directions(string kind)
    {
        await using var echo = new EchoServer();
        await using var connection = await ConnectAsync();
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, echo.Address);

        using var client = await TunnelClient.DialAsync(tunnel, kind, echo.Address);

        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
    }

    [Fact]
    public async Task A_server_that_hangs_up_ends_the_connection()
    {
        await using var connection = await ConnectAsync();

        var e = await Assert.ThrowsAsync<SshException>(HangUpAsync);

        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
        await connection.Closed.WaitAsync();

        // Of the server's processes, the account can end only those that run as itself: its connections.
        async Task HangUpAsync()
        {
            await using var command = await connection.StartCommandAsync(
                PowerShell("Get-Process sshd* | Stop-Process -Force -ErrorAction SilentlyContinue"),
                CancellationToken.None
            );
            await command.ReadToEndAsync();
        }
    }

    /// <summary>
    /// A command line without a sign that <c>cmd</c> acts on. Without the last option PowerShell itself reads the
    /// input.
    /// </summary>
    private static string PowerShell(string script)
    {
        var text = "$ProgressPreference = 'SilentlyContinue'; " + script;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(text));
        return $"powershell -NoProfile -NonInteractive -InputFormat None -EncodedCommand {encoded}";
    }

    private static Task<ITerminalChannel> OpenAsync(ISshConnection connection) =>
        connection.OpenShellAsync(
            "xterm-256color",
            new TerminalSize(80, 24),
            CancellationToken.None
        );

    /// <summary>Reads until a text shows.</summary>
    private static async Task ShowsAsync(ITerminalChannel shell, string text)
    {
        var all = await ReadAsync(shell, all => all.Contains(text, StringComparison.Ordinal));
        Assert.True(all.Contains(text, StringComparison.Ordinal), $"No \"{text}\" in: {all}");
    }

    /// <summary>
    /// Waits for the end after <c>exit 3</c>. The server of Windows 9.5 reports 0 for a program in a terminal, to
    /// every client.
    /// </summary>
    private static async Task EndsAsync(ITerminalChannel shell)
    {
        var exit = shell.WaitForExitAsync(CancellationToken.None);
        var all = await ReadAsync(shell, _ => false);
        Assert.True(await EndedAsync(exit), $"No end after: {all}");
        Assert.Contains(await exit, new ProgramExit?[] { new(0), new(3) });
    }

    private static async Task<bool> EndedAsync(Task exit) =>
        await Task.WhenAny(exit, Task.Delay(TestSettings.Bound)) == exit;

    /// <summary>
    /// Reads until the text is enough, the shell ends or the time is up. Answers what the server's side asks a
    /// terminal: it waits for the place of the cursor.
    /// </summary>
    private static async Task<string> ReadAsync(ITerminalChannel shell, Func<string, bool> isEnough)
    {
        using var bound = new CancellationTokenSource(TestSettings.Bound);
        var all = "";
        var answered = 0;
        var buffer = new byte[4096];
        while (!isEnough(all))
        {
            int count;
            try
            {
                count = await shell.ReadAsync(buffer, bound.Token);
            }
            catch (OperationCanceledException)
            {
                // The caller's failure shows what came instead.
                return all;
            }
            if (count == 0)
            {
                return all;
            }
            all += Encoding.ASCII.GetString(buffer, 0, count);
            for (var asked = all.Split("\u001b[6n").Length - 1; answered < asked; answered++)
            {
                await shell.WriteAsync("\u001b[1;1R");
            }
        }
        return all;
    }

    private static Task<ProgramExit?> ExitAsync(ISshCommand command) =>
        command.WaitForExitAsync(CancellationToken.None).Bounded();

    private static string PathOf(string name)
    {
        Assert.SkipWhen(_server is null, "Only windows-server.ps1 starts the server.");
        return Path.Combine(_server!, name);
    }

    private static async Task<string> TextOfAsync(string name) =>
        (await File.ReadAllTextAsync(PathOf(name))).Trim();

    /// <summary>A user who gives the account's password.</summary>
    private static async Task<Questions> AskedAsync() =>
        new() { Passwords = [await TextOfAsync("password")] };

    private SshTarget Target(params SshCredential[] credentials) =>
        new(
            "127.0.0.1",
            _user,
            int.Parse(File.ReadAllText(PathOf("port")), CultureInfo.InvariantCulture)
        )
        {
            Credentials = credentials,
            KnownHosts = [_folder.File("known_hosts")],
            Timeout = TestSettings.Bound,
        };

    private async Task<ISshConnection> ConnectAsync() =>
        await ConnectAsync(await AskedAsync(), new SshPasswordCredential());

    private Task<ISshConnection> ConnectAsync(
        Questions questions,
        params SshCredential[] credentials
    ) => ConnectAsync(questions, target => target, credentials);

    private Task<ISshConnection> ConnectAsync(
        Questions questions,
        Func<SshTarget, SshTarget> change,
        params SshCredential[] credentials
    ) =>
        new SshConnector(new TestLog(), _workers.Workers).ConnectAsync(
            change(Target(credentials)),
            questions,
            CancellationToken.None
        );
}
