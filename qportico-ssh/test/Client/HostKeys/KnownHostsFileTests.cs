using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>Known-hosts files that are damaged, very large or no files at all, and what the log says.</summary>
public sealed class KnownHostsFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();

    private string FilePath => _folder.File("known_hosts");

    public void Dispose() => _folder.Dispose();

    /// <summary>A plain open of the pipe waits for a writer, and no cancel ends it.</summary>
    [Theory]
    [InlineData("pipe")]
    [InlineData("socket")]
    [InlineData("device")]
    public async Task What_is_no_regular_file_ends_the_attempt(string kind)
    {
        SpecialFiles.SkipOnWindows();
        using var socket = kind == "socket" ? SpecialFiles.MakeSocket(FilePath) : null;
        if (kind == "pipe")
        {
            await SpecialFiles.MakePipeAsync(FilePath);
        }
        else if (kind == "device")
        {
            Links.ToFile(FilePath, "/dev/zero");
        }

        var e = await UnreadableAsync();
        var append = await Record.ExceptionAsync(() =>
            Open("river").AppendAsync(_ => "mock", CancellationToken.None).Bounded()
        );

        Assert.Contains("not a file.", e.Message, StringComparison.Ordinal);
        // Read once: waiting does not make a file of it.
        var tries = 0;
        var watched = new WatchedFiles { Reading = () => tries++ };
        await Assert.ThrowsAsync<SshException>(() =>
            new KnownHostsFile(FilePath, new KnownHostsName("river", 22), watched).ReadAsync(
                CancellationToken.None
            )
        );
        Assert.Equal(1, tries);
        Assert.IsAssignableFrom<IOException>(append);
        if (kind != "socket")
        {
            Assert.IsType<NotAFileException>(append);
        }
    }

    /// <summary>People put the null device there so that no host is remembered.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_null_device_is_an_empty_file_that_remembers_nothing(bool byLink)
    {
        var path = SpecialFiles.NullDevice;
        if (byLink)
        {
            SpecialFiles.SkipOnWindows();
            Links.ToFile(FilePath, path);
            path = FilePath;
        }
        var questions = new Questions();

        await DecideAsync(questions, path);
        await DecideAsync(questions, path);

        var asked = $"trust {MockKeys.P256.Fingerprint}";
        Assert.Equal([asked, asked], questions.Asked);
        Assert.Equal(2, _log.Warnings.Count);
        Assert.All(_log.Warnings, warning =>
        {
            Assert.Contains("was not added to", warning, StringComparison.Ordinal);
            Assert.Contains("keeps nothing", warning, StringComparison.Ordinal);
        });
    }

    /// <summary>Another file can still say that the key is revoked, and nothing hides behind the device.</summary>
    [Fact]
    public async Task The_files_beside_the_null_device_count()
    {
        File.WriteAllText(FilePath, $"@revoked river {MockKeys.P256.Line}\n");

        var e = await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(new Questions(), SpecialFiles.NullDevice, FilePath)
        );

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
    }

    /// <summary>Old shells append UTF-16 to a file in UTF-8. The line below revokes the host's key.</summary>
    [Fact]
    public async Task A_line_in_UTF_16_makes_the_file_unreadable()
    {
        var line = $"river {MockKeys.P256.Line}\n";
        File.WriteAllBytes(
            FilePath,
            [
                .. Encoding.UTF8.GetBytes(line),
                .. Encoding.Unicode.GetBytes($"@revoked * {MockKeys.P256.Line}\r\n"),
            ]
        );

        Assert.Contains("zero byte", (await UnreadableAsync()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_line_that_does_nothing_is_named_once()
    {
        File.WriteAllLines(
            FilePath,
            [
                $"@unknown river {MockKeys.P256.Line}",
                "# a comment",
                $"other {MockKeys.P256.Line}",
                $"|1|damaged {MockKeys.P256.Line}",
                "river ssh-ed25519 AAAA",
                $"river {MockKeys.P384.Line}",
            ]
        );
        var questions = new Questions { TrustOther = _ => SshTrust.Always };

        await DecideAsync(questions);

        // The files are read three times in one attempt.
        Assert.Equal(
            [
                $"{FilePath}: Line 5 has a key that cannot be read",
                $"{FilePath}: Line 1 has an unknown marker, so it does nothing",
                $"{FilePath}: Line 4 has a name that cannot be read, so it does nothing",
            ],
            _log.Warnings
        );
    }

    /// <summary>The key of such a line can be a good one.</summary>
    [Fact]
    public async Task A_misspelled_marker_is_named_once()
    {
        File.WriteAllText(FilePath, $"@REVOKED river {MockKeys.P384.Line}\n");

        await Assert.ThrowsAsync<SshException>(() => DecideAsync(new Questions()));

        Assert.Equal([$"{FilePath}: Line 1 has a misspelled @revoked marker"], _log.Warnings);
    }

    /// <summary>The host is asked about with the strong question, and the user learns why.</summary>
    [Fact]
    public async Task A_host_whose_known_key_is_damaged_is_no_new_one()
    {
        File.WriteAllText(FilePath, $"river {MockKeys.OtherP256.Line[..60]}\n");
        SshHostKeyWarning? warning = null;
        var questions = new Questions
        {
            TrustOther = given =>
            {
                warning = given;
                return SshTrust.No;
            },
        };

        var e = await Assert.ThrowsAsync<SshException>(() => DecideAsync(questions));

        Assert.Equal(SshFailure.HostNotTrusted, e.Failure);
        Assert.True(warning!.HasUnreadable);
        Assert.Equal([$"{FilePath}: Line 1 has a key that cannot be read"], _log.Warnings);
    }

    [Fact]
    public async Task Many_damaged_lines_are_counted()
    {
        File.WriteAllLines(
            FilePath,
            [
                .. Enumerable.Repeat("river damaged", 13),
                .. Enumerable.Repeat($"@mock * {MockKeys.P256.Line}", 14),
                $"river {MockKeys.P256.Line}",
            ]
        );

        await DecideAsync(new Questions());

        Assert.Equal(10 + 10 + 1, _log.Warnings.Count);
        Assert.Equal($"{FilePath}: 7 more lines cannot be read", _log.Warnings.Last());
    }

    [Fact]
    public async Task More_than_10_000_lines_about_the_host_make_the_file_unreadable()
    {
        var line = $"river {MockKeys.OtherP256.Line}\n";
        var most = string.Concat(Enumerable.Repeat(line, KnownHostsFile.MostLines));
        // Lines about others do not count.
        File.WriteAllText(FilePath, $"other {MockKeys.P256.Line}\n{most}");
        var content = await Open("river").ReadAsync(CancellationToken.None).Bounded();
        Assert.Equal(KnownHostsFile.MostLines, content.Lines.Count);

        File.WriteAllText(FilePath, most + line);

        Assert.Contains("10000 lines", (await UnreadableAsync()).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The number of comparisons ends the reading, about a second of work with optimization. Without it the
    /// file takes several, so only the watchdog of the tests bounds this one.
    /// </summary>
    [Fact]
    public async Task Patterns_made_to_be_slow_end_the_attempt()
    {
        var names = string.Join(',', Enumerable.Repeat("*" + new string('a', 126) + "b", 500));
        var line = $"{names} {MockKeys.P256.Line}\n";
        File.WriteAllText(
            FilePath,
            string.Concat(Enumerable.Repeat(line, KnownHostsFile.Longest / line.Length))
        );

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Open(new string('a', 253)).ReadAsync(CancellationToken.None)
        );

        Assert.Equal((SshFailure.KnownHostsUnreadable, FilePath), (e.Failure, e.FilePath));
        Assert.Contains("too long to compare", e.Message, StringComparison.Ordinal);
    }

    /// <summary>One line can hold every pattern of the file, so each comparison looks at the count.</summary>
    [Fact]
    public void The_comparisons_end_within_a_line()
    {
        var patterns = string.Join(',', Enumerable.Repeat("*" + new string('a', 126) + "b", 500));
        var name = Encoding.ASCII.GetBytes(new string('a', 253));
        var steps = HostPattern.MostSteps - 100;

        HostPattern.MatchesList(Encoding.ASCII.GetBytes(patterns), name, ref steps);

        Assert.Equal(HostPattern.MostSteps + 1, steps);
    }

    private async Task<SshException> UnreadableAsync()
    {
        var e = await Assert.ThrowsAsync<SshException>(() => DecideAsync(new Questions()));
        Assert.Equal((SshFailure.KnownHostsUnreadable, FilePath), (e.Failure, e.FilePath));
        return e;
    }

    private KnownHostsFile Open(string host) =>
        new(FilePath, new KnownHostsName(host, 22), OsTraits.Current);

    private Task DecideAsync(Questions questions) => DecideAsync(questions, FilePath);

    private Task DecideAsync(Questions questions, params string[] paths) =>
        new HostKeyDecision(
            new SshTarget("river", "someone") { KnownHosts = paths },
            questions,
            _log,
            OsTraits.Current,
            TimeProvider.System
        )
            .DecideAsync(new(MockKeys.P256), CancellationToken.None)
            .Bounded();
}
