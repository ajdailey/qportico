using System.Globalization;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// What each login on an <see cref="OpenSshHost"/> runs in place of the account's shell:
/// <c>/bin/sh</c> with an environment of its own, a home folder of the test and no history.
/// </summary>
/// <remarks>
/// <c>sshd</c> starts the forced command with <c>-c</c> through the account's login shell. The home
/// folder in <c>SetEnv</c> makes that shell look for its start files in the test's folder. It still
/// reads the files of the system, such as <c>/etc/zshenv</c>.
/// </remarks>
internal sealed class NeutralShell
{
    internal const string Prompt = "ready> ";

    /// <summary>The files a shell or <c>less</c> writes in a home folder without a request.</summary>
    private static readonly string[] _written =
    [
        ".bash_history",
        ".zsh_history",
        ".sh_history",
        ".zcompdump",
        ".lesshst",
    ];

    private readonly string _script;
    private readonly string _before;

    private NeutralShell(string home, string accountHome, string script)
    {
        Home = home;
        AccountHome = accountHome;
        _script = script;
        _before = State();
    }

    /// <summary>The home folder of the programs on the host.</summary>
    internal string Home { get; }

    /// <summary>The home folder in the system's account data, which <c>HOME</c> can hide.</summary>
    internal string AccountHome { get; }

    /// <summary>
    /// The lines for the server. They go before all others, because the first value counts.
    /// </summary>
    internal string[] Configuration =>
        [
            $"SetEnv \"HOME={Home}\"",
            $"ForceCommand exec /bin/sh '{_script}'",
            "PermitUserRC no",
            "PermitUserEnvironment no",
        ];

    /// <summary>Makes the home folder and the script.</summary>
    /// <param name="folder">Receives both.</param>
    internal static async Task<NeutralShell> CreateAsync(string folder)
    {
        Assert.DoesNotContain('\'', folder);
        var account = Environment.UserName;
        Assert.All(account, each =>
            Assert.True(char.IsLetterOrDigit(each) || "._-".Contains(each))
        );
        var home = Directory.CreateDirectory(Path.Combine(folder, "home")).FullName;
        var start = Path.Combine(folder, "shrc");
        await File.WriteAllTextAsync(start, $"PS1='{Prompt}'\nunset HISTFILE\n");
        var script = Path.Combine(folder, "login.sh");
        await File.WriteAllTextAsync(
            script,
            $$"""
            cd '{{home}}' || exit 1
            if [ "${SSH_ORIGINAL_COMMAND+set}" ]; then
                set -- -c "$SSH_ORIGINAL_COMMAND"
            else
                set -- -i
            fi
            exec /usr/bin/env -i HOME='{{home}}' ENV='{{start}}' SHELL=/bin/sh PATH="$PATH" \
                LC_ALL=C.UTF-8 LESSHISTFILE=- SSH_CONNECTION="$SSH_CONNECTION" \
                ${TERM:+"TERM=$TERM"} \
                ${SSH_AUTH_SOCK:+"SSH_AUTH_SOCK=$SSH_AUTH_SOCK"} /bin/sh "$@"

            """.ReplaceLineEndings("\n")
        );
        return new NeutralShell(
            home,
            await Tool.RunAsync("/bin/sh", ["-c", $"printf %s ~{account}"]),
            script
        );
    }

    /// <summary>
    /// Fails when a login ran something else. A changed file of the account is only a notice, as
    /// other programs of the account write there too.
    /// </summary>
    /// <param name="log">The lines of the server, at level VERBOSE.</param>
    internal void Verify(IEnumerable<string> log)
    {
        var after = State();
        if (_before != after)
        {
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"NOTICE: a file in {AccountHome} changed during the test, by it or by another "
                    + $"program.\nBefore:\n{_before}\nAfter:\n{after}"
            );
        }
        Assert.DoesNotContain(log, line =>
            line.StartsWith("Starting session:", StringComparison.Ordinal)
            && !line.Contains(
                $"forced-command (config) 'exec /bin/sh '{_script}''",
                StringComparison.Ordinal
            )
        );
    }

    private string State() =>
        string.Join(
            '\n',
            _written
                .Select(name => new FileInfo(Path.Combine(AccountHome, name)))
                .Select(file =>
                    file.Exists
                        ? string.Create(
                            CultureInfo.InvariantCulture,
                            $"{file.Name} {file.Length} {file.LastWriteTimeUtc:O}"
                        )
                        : file.Name + " absent"
                )
        );
}
