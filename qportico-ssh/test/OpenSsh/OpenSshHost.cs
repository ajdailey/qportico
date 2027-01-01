using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// The system's OpenSSH server, run by the test's account on a loopback port with its own
/// configuration, host key and authorized key. It reads nothing from the account's <c>.ssh</c>
/// folder. Each login runs the <see cref="NeutralShell"/>, and the end of the host verifies that.
/// </summary>
internal sealed class OpenSshHost : IAsyncDisposable
{
    internal const string Passphrase = "mock-passphrase";

    /// <summary>
    /// Runs its arguments, and ends that program once its own input ends. The test's process holds
    /// the input open, so the server also ends when that process is killed. The watcher compares
    /// its parent first: after the program has ended, another one can have its number.
    /// </summary>
    private const string _lifeline = """
        #!/bin/sh
        exec 3<&0
        /bin/sh -c '
            while read -r _; do :; done
            [ "$(ps -o ppid= -p $$ | tr -d " ")" = "$PPID" ] && kill "$PPID"
        ' <&3 3<&- >/dev/null 2>&1 &
        exec "$@" </dev/null 3<&-

        """;

    private static readonly string? _server = Tool.Find("sshd");

    private readonly string _folder;
    private readonly ConcurrentQueue<string> _log = [];
    private readonly string _publicHostKey;
    private readonly NeutralShell _shell;
    private Process? _process;
    private Task _reading = Task.CompletedTask;

    private OpenSshHost(string folder, string publicHostKey, NeutralShell shell)
    {
        _shell = shell;
        _folder = folder;
        _publicHostKey = publicHostKey;
    }

    internal int Port { get; private set; }

    /// <summary>The private key it accepts, encrypted with <see cref="Passphrase"/>.</summary>
    internal string KeyFile => Path.Combine(_folder, "user_key");

    /// <summary>The home folder of the programs on the host.</summary>
    internal string Home => _shell.Home;

    /// <summary>The account's own home folder, which no login may use.</summary>
    internal string AccountHome => _shell.AccountHome;

    /// <summary>The lines the server has logged.</summary>
    internal IReadOnlyCollection<string> Lines => _log;

    private string Log => string.Join('\n', _log);

    /// <summary>Skips the test where the server cannot run.</summary>
    internal static void SkipWhereMissing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows sshd runs only as a service.");
        Assert.SkipWhen(_server is null, "sshd is not installed.");
        Assert.SkipWhen(
            string.IsNullOrEmpty(Environment.UserName),
            "The account has no name to log in with."
        );
    }

    /// <summary>
    /// Whether the server knows an option and its value. One it does not know keeps it from starting,
    /// and the version alone does not tell: systems add options to older ones, and remove algorithms.
    /// </summary>
    internal static async Task<bool> KnowsAsync(string option)
    {
        // Checks a configuration and ends; the missing host key makes it fail either way.
        var (_, _, errors) = await Tool.TryAsync(_server!, ["-t", "-f", "/dev/null", "-o", option]);
        return !errors.Contains("command-line", StringComparison.Ordinal);
    }

    /// <summary>Starts a server.</summary>
    /// <param name="folder">Receives its files.</param>
    /// <param name="options">Lines added to its configuration.</param>
    internal static Task<OpenSshHost> StartAsync(string folder, params string[] options) =>
        StartAsync(folder, () => Task.CompletedTask, options);

    /// <summary>Starts a server.</summary>
    /// <param name="folder">Receives its files.</param>
    /// <param name="prepare">Runs once its host key is there.</param>
    /// <param name="options">Lines added to its configuration.</param>
    internal static async Task<OpenSshHost> StartAsync(
        string folder,
        Func<Task> prepare,
        params string[] options
    )
    {
        Directory.CreateDirectory(folder);
        await Tool.GenerateKeyAsync(Path.Combine(folder, "host_key"), "");
        var host = new OpenSshHost(
            folder,
            await File.ReadAllTextAsync(Path.Combine(folder, "host_key.pub")),
            await NeutralShell.CreateAsync(folder)
        );
        await prepare();
        await Tool.GenerateKeyAsync(host.KeyFile, Passphrase);
        await Tool.WriteProgramAsync(Path.Combine(folder, "serve.sh"), _lifeline);
        try
        {
            for (var attempt = 1; !await host.TryListenAsync(options); attempt++)
            {
                Assert.True(attempt < 5, $"sshd did not start:\n{host.Log}");
            }
            return host;
        }
        catch
        {
            await host.EndAsync();
            TestContext.Current.TestOutputHelper?.WriteLine(host.Log);
            throw;
        }
    }

    /// <summary>Accepts one more public key.</summary>
    /// <param name="line">The key as <c>ssh-keygen</c> writes it.</param>
    internal Task AcceptAsync(string line) =>
        File.AppendAllTextAsync(KeyFile + ".pub", line.TrimEnd() + "\n");

    /// <summary>A target that knows the host's key.</summary>
    internal SshTarget Target(string knownHosts, params SshCredential[] credentials)
    {
        File.WriteAllText(knownHosts, $"[127.0.0.1]:{Port} {_publicHostKey}");
        return new SshTarget("127.0.0.1", Environment.UserName, Port)
        {
            Credentials = credentials,
            KnownHosts = [knownHosts],
            Timeout = TestSettings.Bound,
        };
    }

    /// <summary>Ends the server and every session at once.</summary>
    internal void Kill() => _process!.Kill(entireProcessTree: true);

    /// <summary>Lets go of the server as a killed test process does, and waits for its end.</summary>
    internal async Task LetGoAsync()
    {
        _process!.StandardInput.Close();
        await _process.WaitForExitAsync().Bounded();
    }

    public async ValueTask DisposeAsync()
    {
        await EndAsync();
        // Shown when the test fails.
        TestContext.Current.TestOutputHelper?.WriteLine(Log);
        _shell.Verify(_log);
    }

    /// <summary>
    /// The server cannot pick a free port itself, so another program can take the one found here;
    /// the caller then tries again.
    /// </summary>
    private async Task<bool> TryListenAsync(string[] options)
    {
        using (var probe = new Socket(SocketType.Stream, ProtocolType.Tcp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            Port = ((IPEndPoint)probe.LocalEndPoint!).Port;
        }
        var configuration = Path.Combine(_folder, "sshd_config");
        await File.WriteAllLinesAsync(
            configuration,
            [
                .. _shell.Configuration,
                $"Port {Port}",
                "ListenAddress 127.0.0.1",
                $"HostKey \"{Path.Combine(_folder, "host_key")}\"",
                $"AuthorizedKeysFile \"{KeyFile}.pub\"",
                "PidFile none",
                // The temporary folder's parents are not only the account's.
                "StrictModes no",
                "PasswordAuthentication no",
                "KbdInteractiveAuthentication no",
                .. options.Any(option => option.StartsWith("LogLevel ", StringComparison.Ordinal))
                    ? Array.Empty<string>()
                    : ["LogLevel VERBOSE"],
                .. options,
            ]
        );
        var start = new ProcessStartInfo(
            Path.Combine(_folder, "serve.sh"),
            [_server!, "-D", "-e", "-f", configuration]
        )
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        _process = Process.Start(start)!;
        var listening = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        _reading = ReadAsync(_process.StandardError, listening);
        if (await listening.Task.Bounded())
        {
            return true;
        }
        await EndAsync();
        return false;
    }

    private async Task ReadAsync(StreamReader output, TaskCompletionSource<bool> listening)
    {
        while (await output.ReadLineAsync() is { } line)
        {
            _log.Enqueue(line);
            if (line.StartsWith("Server listening on", StringComparison.Ordinal))
            {
                listening.TrySetResult(true);
            }
        }
        listening.TrySetResult(false);
    }

    private async Task EndAsync()
    {
        if (_process is not { } process)
        {
            return;
        }
        _process = null;
        using (process)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            await process.WaitForExitAsync().Bounded();
            await _reading.Bounded();
        }
    }
}
