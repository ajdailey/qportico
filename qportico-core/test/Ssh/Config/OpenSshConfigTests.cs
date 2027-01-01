using System.Globalization;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>
/// Reads the same files as <c>ssh -G</c>, which prints the settings for a host and connects to nothing.
/// <c>-F</c> keeps it away from the account's own files.
/// </summary>
/// <remarks>
/// Where this program differs on purpose, other tests say so: damage in a block for another host, unknown
/// keywords, tokens in <c>User</c> (from OpenSSH 10.0), <c>Match exec</c>, <c>Match !final</c> (9.6 reads
/// again for it), names of services as ports, <c>SendEnv</c> twice after a second reading, and patterns of
/// <c>Include</c> that are refused here.
/// </remarks>
public sealed class OpenSshConfigTests : IDisposable
{
    /// <summary>
    /// The random files; <c>QPORTICO_CONFIG_FILES</c> gives a longer run more, and <c>QPORTICO_FUZZ_SEED</c>
    /// others.
    /// </summary>
    private static readonly int _files = TestSettings.Number(
        "QPORTICO_CONFIG_FILES",
        100,
        1,
        int.MaxValue
    );

    private static readonly string[] _hosts = ["alpha", "beta.example", "10.0.0.7", "Alpha"];

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Random_files_give_the_settings_of_OpenSSH()
    {
        await SkipWithoutToolAsync();
        Assert.SkipWhen(
            await TheirsAsync("ProxyJump none\nProxyCommand mock\n", "alpha") is { } known
                && !known.Contains("proxycommand mock", StringComparison.Ordinal),
            "This ssh ignores ProxyCommand after \"ProxyJump none\", as 9.9 does; 9.6, 10.2 and 10.6 do not"
        );
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var i = 0; i < _files; i++)
        {
            // Those of all rounds together would be more files than we read.
            foreach (var old in Directory.GetFiles(_folder.Path))
            {
                File.Delete(old);
            }
            var text = new RandomConfig(random, _folder).File(depth: 0);
            var host = _hosts[random.Next(_hosts.Length)];
            await CompareAsync(text, host, $"seed {TestSettings.FuzzSeed}, file {i}");
        }
    }

    [Theory]
    [InlineData("User=a=b")]
    [InlineData("User==b")]
    [InlineData("\"User\" b")]
    [InlineData("User a\"b c\"d")]
    [InlineData("User a\\ b")]
    [InlineData("User 'a \\' b'")]
    [InlineData("User a\\b")]
    [InlineData("User a#b # c")]
    [InlineData("User\tb\t\f\r")]
    [InlineData("Hostname %h.EXAMPLE")]
    [InlineData("ConnectTimeout 1H2m3")]
    [InlineData("ConnectTimeout 2w")]
    [InlineData("ServerAliveInterval none")]
    [InlineData("LocalForward [::1]:83 [::1]:84")]
    [InlineData("LocalForward localhost:83 h:84")]
    [InlineData("RemoteForward 0 h:80")]
    [InlineData("ProxyCommand nc \"%h\"  -x 'a b' %p # x")]
    [InlineData("ProxyCommand = = nc")]
    [InlineData("RemoteCommand top # x")]
    [InlineData("SetEnv A=1 A=2 B=\"x=y z\"\nSetEnv C=3")]
    public async Task One_line_gives_the_setting_of_OpenSSH(string text)
    {
        await SkipWithoutToolAsync();

        await CompareAsync(text, "alpha", text);
    }

    [Theory]
    [InlineData("User = = b")]
    [InlineData("User \"a")]
    [InlineData("User \"\"")]
    [InlineData("User a b")]
    [InlineData("Port 0")]
    [InlineData("Port 65536")]
    [InlineData("IdentitiesOnly on")]
    [InlineData("ConnectTimeout 5x")]
    [InlineData("ConnectTimeout -5")]
    [InlineData("Host")]
    [InlineData("Host nothing\nMatch host")]
    [InlineData("Match all host alpha")]
    [InlineData("Match nothing alpha")]
    [InlineData("Include")]
    [InlineData("SetEnv A")]
    [InlineData("SendEnv A=b")]
    [InlineData("LocalForward 1:h:80")]
    [InlineData("LocalForward ::1:84 h:1")]
    [InlineData("LocalForward 0 h:80")]
    [InlineData("DynamicForward 1 2")]
    [InlineData("UserKnownHostsFile none /a")]
    [InlineData("ProxyCommand")]
    public async Task What_OpenSSH_refuses_is_refused(string text)
    {
        await SkipWithoutToolAsync();

        Assert.Null(await TheirsAsync(text, "alpha"));
        Assert.Null(await OursAsync(text, "alpha"));
    }

    /// <summary>The manual page does not say it: the included file asks for the second reading all the same.</summary>
    [Theory]
    [InlineData("Match final host nothing", "Include {folder}/inc")]
    [InlineData("Match final host nothing", "Include {folder}/in[a-c]")]
    [InlineData("Host nothing\nMatch host nothing final", "Include {folder}/inc")]
    [InlineData("User inside", "Include {folder}/inc")]
    public async Task An_include_in_a_block_for_another_host_gives_the_settings_of_OpenSSH(
        string included,
        string line
    )
    {
        await SkipWithoutToolAsync();
        await File.WriteAllTextAsync(
            _folder.File("inc"),
            included,
            TestContext.Current.CancellationToken
        );

        await CompareAsync(
            $"Host db\nHostname db.corp\nHost *.corp\nProxyJump gate\nHost other\n{line}\n",
            "db",
            included
        );
    }

    /// <summary>The names stand for the files that a pattern finds in a folder of a few odd ones.</summary>
    [Theory]
    [InlineData("[0-9]*.conf")]
    [InlineData("[!0-9]*.conf")]
    [InlineData("[^0-9]*.conf")]
    [InlineData("[]].conf")]
    [InlineData("[]a].conf")]
    [InlineData("[!]a].conf")]
    [InlineData("[a-].conf")]
    [InlineData("[-a].conf")]
    [InlineData("[z-a].conf")]
    [InlineData("[A-b].conf")]
    [InlineData("[a-b-c].conf")]
    [InlineData("[+--].conf")]
    [InlineData("[]-a].conf")]
    [InlineData("[[].conf")]
    [InlineData("[[a].conf")]
    [InlineData("[a^].conf")]
    [InlineData("[^^].conf")]
    [InlineData("[!!].conf")]
    [InlineData("[.]h.conf")]
    [InlineData(".[h].conf")]
    [InlineData("?.conf")]
    [InlineData("[\u00E9].conf")]
    [InlineData("*[]]")]
    [InlineData("a]")]
    [InlineData("{a,b}.conf")]
    public async Task A_pattern_finds_the_files_that_OpenSSH_finds(string pattern)
    {
        await SkipWithoutToolAsync();
        string[] names =
        [
            .. "1a a B b - ] [ ! ^ \u00E9 .h ab".Split(' ').Select(name => $"{name}.conf"),
            "a]",
        ];
        Directory.CreateDirectory(_folder.File("c"));
        for (var i = 0; i < names.Length; i++)
        {
            await File.WriteAllTextAsync(
                _folder.File("c", names[i]),
                Line($"DynamicForward {i + 1}\n"),
                TestContext.Current.CancellationToken
            );
        }
        var text = $"Include \"{{folder}}/c/{pattern}\"";

        Assert.Equal(await TheirsAsync(text, "alpha"), await OursAsync(text, "alpha"));
    }

    private async Task CompareAsync(string text, string host, string about)
    {
        Write(text);
        if (await DifferAsync(host))
        {
            await ShrinkAsync(host);
            text = File.ReadAllText(_folder.File("config"));
            Assert.Fail(
                $"{about}, host {host}\n{text}\n{Included()}\n"
                    + $"ours\n{await OursAsync(text, host)}\n"
                    + $"theirs\n{await TheirsAsync(text, host) ?? "refused"}"
            );
        }
    }

    private async Task<bool> DifferAsync(string host)
    {
        var text = await File.ReadAllTextAsync(_folder.File("config"));
        return await TheirsAsync(text, host) is not { } theirs
            || await OursAsync(text, host) != theirs;
    }

    /// <summary>Takes out each line that the difference does not need.</summary>
    private async Task ShrinkAsync(string host)
    {
        foreach (var path in Directory.GetFiles(_folder.Path).Order(StringComparer.Ordinal))
        {
            List<string> lines = [.. await File.ReadAllLinesAsync(path)];
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                var line = lines[i];
                lines.RemoveAt(i);
                await File.WriteAllLinesAsync(path, lines);
                if (!await DifferAsync(host))
                {
                    lines.Insert(i, line);
                    await File.WriteAllLinesAsync(path, lines);
                }
            }
        }
    }

    private string Included() =>
        string.Join(
            '\n',
            Directory
                .GetFiles(_folder.Path)
                .Where(path => Path.GetFileName(path) != "config")
                .Order(StringComparer.Ordinal)
                .Where(path => new FileInfo(path).Length > 0)
                .Select(path => $"--- {Path.GetFileName(path)}\n{File.ReadAllText(path)}")
        );

    private static async Task SkipWithoutToolAsync()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "The ssh of Windows is older and has other rules for paths"
        );
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        Assert.SkipUnless(
            path.Any(folder => File.Exists(Path.Combine(folder, "ssh"))),
            "ssh is not installed"
        );
        await Task.CompletedTask;
    }

    /// <summary>Returns the settings we use as ssh prints them; null when it refuses the file.</summary>
    private async Task<string?> TheirsAsync(string text, string host)
    {
        var (code, output, _) = await ChildTest.TryAsync(
            "ssh",
            ["-G", "-F", Write(text), "--", host]
        );
        if (code != 0)
        {
            return null;
        }
        string[] names =
        [
            "hostname",
            "user",
            "port",
            "connecttimeout",
            "serveraliveinterval",
            "identitiesonly",
            "identityfile",
            "proxyjump",
            "proxycommand",
            "remotecommand",
            "localforward",
            "remoteforward",
            "dynamicforward",
            "setenv",
        ];
        var lines = output
            .Split('\n')
            .Where(line => names.Contains(line.Split(' ')[0]))
            // Its default list of keys, and a value that says so.
            .Where(line => !line.StartsWith("identityfile ~/.ssh/id_", StringComparison.Ordinal))
            .Where(line => line is not ("connecttimeout none" or "connecttimeout 0"));
        return string.Join('\n', lines.Order(StringComparer.Ordinal));
    }

    /// <summary>Returns the same lines for our reading; null when we refuse the file.</summary>
    private async Task<string?> OursAsync(string text, string host)
    {
        var query = new ConfigQuery(host, _folder.Path, Environment.UserName)
        {
            UserFile = Write(text),
        };
        HostConfig config;
        try
        {
            config = await HostConfig.ReadAsync(
                query,
                new ConfigFiles(OsTraits.Current),
                TestContext.Current.CancellationToken
            );
        }
        catch (ConfigException)
        {
            // The caller compares this with the refusal of ssh.
            return null;
        }
        List<string> lines =
        [
            // It prints the typed name in lower case too.
            $"hostname {config.Host.ToLowerInvariant()}",
            $"user {config.User ?? query.LocalUser}",
            Line($"port {config.Port ?? 22}"),
            Line($"serveraliveinterval {config.KeepAlive?.TotalSeconds ?? 0}"),
            $"identitiesonly {(config.IdentitiesOnly == true ? "yes" : "no")}",
        ];
        if (config.ConnectTimeout is { } time)
        {
            lines.Add(Line($"connecttimeout {time.TotalSeconds}"));
        }
        lines.AddRange((config.IdentityFiles ?? []).Select(file => $"identityfile {file.Value}"));
        if (config.Jumps is { } jumps)
        {
            lines.Add($"proxyjump {string.Join(',', jumps.Value)}");
        }
        if (config.ProxyCommand is { } proxy)
        {
            lines.Add($"proxycommand {proxy.Value}");
        }
        if (config.RemoteCommand is { } command)
        {
            lines.Add($"remotecommand {command.Value}");
        }
        lines.AddRange(config.Forwards.Select(forward => Forward(forward.Value)));
        lines.AddRange(config.Variables.Select(each => $"setenv {each.Name}={each.Value}"));
        return string.Join('\n', lines.Order(StringComparer.Ordinal));
    }

    private static string Forward(ConfigForward forward)
    {
        var name = forward.Kind.ToString().ToLowerInvariant() + "forward";
        var bind = forward.Bind is null ? "" : $"[{forward.Bind}]:";
        var target = forward.Host is null ? "" : $" [{forward.Host}]:{forward.HostPort}";
        return Line($"{name} {bind}{forward.Port}{target}");
    }

    private static string Line(FormattableString text) =>
        text.ToString(CultureInfo.InvariantCulture);

    private string Write(string text)
    {
        var path = _folder.File("config");
        File.WriteAllText(path, text.Replace("{folder}", _folder.Path, default));
        return path;
    }
}
