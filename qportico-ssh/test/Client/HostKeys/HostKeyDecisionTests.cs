using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The decision on a host's key with real files: the questions, and what is written.</summary>
public sealed class HostKeyDecisionTests : IDisposable
{
    private static readonly string _good = $"river {MockKeys.P256.Line}";
    private static readonly string _otherType = $"river {MockKeys.P384.Line}";

    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();

    private string First => _folder.File("ssh", "known_hosts");

    private string Second => _folder.File("second");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_known_key_asks_nothing_and_writes_nothing()
    {
        File.WriteAllText(Second, _good);
        var questions = new Questions();

        await DecideAsync(questions);

        Assert.Empty(questions.Asked);
        Assert.False(File.Exists(First));
    }

    [Theory]
    [InlineData("@revoked river KEY", SshFailure.HostKeyRevoked)]
    [InlineData("river OTHER", SshFailure.HostKeyChanged)]
    [InlineData("@revoked river damaged", SshFailure.KnownHostsUnreadable)]
    public async Task Some_keys_end_the_attempt_without_a_question(string line, SshFailure failure)
    {
        Write(First, failure == SshFailure.HostKeyChanged ? "" : _good + "\n");
        File.WriteAllText(
            Second,
            line.Replace("KEY", MockKeys.P256.Line, StringComparison.Ordinal)
                .Replace("OTHER", MockKeys.OtherP256.Line, StringComparison.Ordinal)
        );
        var questions = new Questions();

        var e = await FailAsync(questions);

        Assert.Equal(failure, e.Failure);
        Assert.Empty(questions.Asked);
        if (failure == SshFailure.KnownHostsUnreadable)
        {
            Assert.Equal(Second, e.FilePath);
            Assert.Contains("line, 1,", e.Message, StringComparison.Ordinal);
            Assert.Contains(_log.Warnings, line =>
                line.EndsWith(
                    "second: Line 1 has a key that cannot be read",
                    StringComparison.Ordinal
                )
            );
        }
        else
        {
            Assert.Equal(MockKeys.P256.Fingerprint, e.HostKey!.Fingerprint);
        }
    }

    [Theory]
    [InlineData(SshTrust.No, false)]
    [InlineData(SshTrust.Once, false)]
    [InlineData(SshTrust.Always, false)]
    [InlineData((SshTrust)99, false)]
    [InlineData(SshTrust.No, true)]
    [InlineData(SshTrust.Once, true)]
    [InlineData(SshTrust.Always, true)]
    [InlineData((SshTrust)99, true)]
    public async Task Only_always_writes_and_no_ends_the_attempt(SshTrust answer, bool isOther)
    {
        var before = isOther ? _otherType + "\n" : "";
        Write(First, before);
        var questions = new Questions
        {
            Trust = (_, _) => ValueTask.FromResult(answer),
            TrustOther = _ => answer,
        };

        if (answer is SshTrust.Once or SshTrust.Always)
        {
            await DecideAsync(questions);
        }
        else
        {
            var e = await FailAsync(questions);
            Assert.Equal(SshFailure.HostNotTrusted, e.Failure);
            Assert.Equal(MockKeys.P256.Fingerprint, e.HostKey!.Fingerprint);
        }

        Assert.Equal(
            before + (answer == SshTrust.Always ? _good + "\n" : ""),
            File.ReadAllText(First)
        );
        var kind = isOther ? "trust other" : "trust";
        Assert.Equal([$"{kind} {MockKeys.P256.Fingerprint}"], questions.Asked);
    }

    /// <summary>Under the lock the other files still count, or the answer would fit no question.</summary>
    [Fact]
    public async Task A_key_known_in_another_file_does_not_stop_the_write()
    {
        File.WriteAllText(Second, _otherType);
        var questions = new Questions { TrustOther = _ => SshTrust.Always };

        await DecideAsync(questions);

        Assert.Equal([$"trust other {MockKeys.P256.Fingerprint}"], questions.Asked);
        Assert.Equal(_good + "\n", File.ReadAllText(First));
        Assert.Equal(_otherType, File.ReadAllText(Second));
    }

    [Fact]
    public async Task The_warning_names_the_known_keys()
    {
        Write(First, $"{_otherType}\n@cert-authority river {MockKeys.P521.Line}");
        SshHostKeyWarning? seen = null;
        var questions = new Questions
        {
            TrustOther = warning =>
            {
                seen = warning;
                return SshTrust.Once;
            },
        };

        await DecideAsync(questions);

        Assert.Equal(
            [new SshHostKey("river", 22, MockKeys.P384.Type, MockKeys.P384.Fingerprint)],
            seen!.Known
        );
        Assert.Equal(SshCertificateProblem.Missing, seen.Certificate);
    }

    /// <summary>What another program writes while the user reads the question counts.</summary>
    [Theory]
    [InlineData("river KEY", SshTrust.Once, null)]
    [InlineData("river KEY", SshTrust.Always, null)]
    [InlineData("river OTHER", SshTrust.Once, SshFailure.HostKeyChanged)]
    [InlineData("river OTHER", SshTrust.Always, SshFailure.HostKeyChanged)]
    [InlineData("@revoked river KEY", SshTrust.Once, SshFailure.HostKeyRevoked)]
    [InlineData("@revoked river KEY", SshTrust.Always, SshFailure.HostKeyRevoked)]
    public async Task A_line_added_during_the_question_decides(
        string line,
        SshTrust answer,
        SshFailure? failure
    )
    {
        line = line.Replace("KEY", MockKeys.P256.Line, StringComparison.Ordinal)
            .Replace("OTHER", MockKeys.OtherP256.Line, StringComparison.Ordinal);
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                Write(First, line);
                return ValueTask.FromResult(answer);
            },
        };

        if (failure is null)
        {
            await DecideAsync(questions);
        }
        else
        {
            Assert.Equal(failure, (await FailAsync(questions)).Failure);
        }

        Assert.Equal(line, File.ReadAllText(First));
        Assert.Single(questions.Asked);
    }

    /// <summary>An answer to the plain question is none to the strong one.</summary>
    [Theory]
    [InlineData(SshTrust.Once)]
    [InlineData(SshTrust.Always)]
    public async Task Another_question_is_asked_when_the_file_raises_one(SshTrust answer)
    {
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                Write(First, _otherType + "\n");
                return ValueTask.FromResult(answer);
            },
        };

        Assert.Equal(SshFailure.HostNotTrusted, (await FailAsync(questions)).Failure);

        Assert.Equal(
            [$"trust {MockKeys.P256.Fingerprint}", $"trust other {MockKeys.P256.Fingerprint}"],
            questions.Asked
        );
        Assert.Equal(_otherType + "\n", File.ReadAllText(First));
    }

    /// <summary>
    /// A line written after the last reading and before the lock: the file is judged once more under it.
    /// </summary>
    [Theory]
    [InlineData("KEY", null)]
    [InlineData("OTHER", SshFailure.HostKeyChanged)]
    public async Task A_line_added_right_before_the_write_decides(string key, SshFailure? failure)
    {
        var line = key == "KEY" ? _good : $"river {MockKeys.OtherP256.Line}";
        var os = new WatchedFiles { Appending = () => Write(First, line) };

        if (failure is null)
        {
            await DecideAsync(new Questions(), os);
        }
        else
        {
            Assert.Equal(failure, (await FailAsync(new Questions(), os)).Failure);
        }

        Assert.Equal(line, File.ReadAllText(First));
    }

    [Fact]
    public async Task Two_logins_at_once_write_one_line()
    {
        const int Logins = 8;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        var questions = new Questions
        {
            Trust = async (_, _) =>
            {
                if (Interlocked.Increment(ref asked) == Logins)
                {
                    all.SetResult();
                }
                await all.Task.Bounded();
                return SshTrust.Always;
            },
        };

        await Task.WhenAll(Enumerable.Range(0, Logins).Select(_ => DecideAsync(questions)));

        Assert.Equal(_good + "\n", File.ReadAllText(First));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("# comment\n", "# comment\n")]
    [InlineData("# comment", "# comment\n")]
    [InlineData("other KEY", "other KEY\n")]
    [InlineData("# comment\r\n", "# comment\r\n")]
    [InlineData("# comment\r", "# comment\r\n")]
    public async Task A_new_line_never_joins_the_last_one(string before, string kept)
    {
        Write(First, before.Replace("KEY", MockKeys.P384.Line, StringComparison.Ordinal));

        await DecideAsync(new Questions());

        Assert.Equal(
            kept.Replace("KEY", MockKeys.P384.Line, StringComparison.Ordinal) + _good + "\n",
            File.ReadAllText(First)
        );
    }

    [Fact]
    public async Task The_name_is_hashed_when_the_file_hides_others()
    {
        var before =
            $"{new KnownHostsName("other", 22).Write(hashed: true)} {MockKeys.P384.Line}\n";
        Write(First, before);

        await DecideAsync(new Questions());

        var text = File.ReadAllText(First);
        Assert.StartsWith(before + "|1|", text, StringComparison.Ordinal);
        Assert.DoesNotContain("river", text, StringComparison.Ordinal);
        var questions = new Questions();
        await DecideAsync(questions);
        Assert.Empty(questions.Asked);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("river,*")]
    [InlineData("!river")]
    [InlineData("river ssh-ed25519")]
    [InlineData("river\n*")]
    [InlineData("#river")]
    [InlineData("@cert-authority")]
    [InlineData("@revoked")]
    [InlineData("ti\u202Etan")]
    public async Task A_name_with_another_meaning_is_never_written(string host)
    {
        await DecideAsync(new Questions(), host: host);

        Assert.False(File.Exists(First));
        Assert.Contains("not remembered", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_file_the_login_goes_on_with_a_warning()
    {
        var target = new SshTarget("river", "someone") { KnownHosts = [] };

        await new HostKeyDecision(
            target,
            new Questions(),
            _log,
            OsTraits.Current,
            TimeProvider.System
        )
            .DecideAsync(new(MockKeys.P256), CancellationToken.None)
            .Bounded();

        Assert.Single(_log.Warnings);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task A_line_that_did_not_arrive_whole_is_written_once_more(int broken, bool warns)
    {
        await DecideAsync(new Questions(), new WatchedFiles { BrokenWrites = broken });

        var half = _good[..((_good.Length + 1) / 2)];
        Assert.StartsWith(half + "\n", File.ReadAllText(First), StringComparison.Ordinal);
        Assert.Equal(!warns, File.ReadAllLines(First).Contains(_good));
        Assert.Equal(warns, !_log.Warnings.IsEmpty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_write_is_a_warning(bool denied)
    {
        var os = new WatchedFiles
        {
            Appending = () =>
                throw (
                    denied ? new UnauthorizedAccessException("mock") : new IOException("disk full")
                ),
        };

        await DecideAsync(new Questions(), os);

        Assert.False(File.Exists(First));
        Assert.Contains("was not added", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    /// <summary>Another program of ours writes, and does not end within the wait.</summary>
    [Fact]
    public async Task A_file_with_another_writer_gets_no_line()
    {
        Write(First, "# comment\n");
        FileStream? held = null;
        var os = new WatchedFiles
        {
            Appending = () =>
                held = new FileStream(
                    First,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    OsTraits.Current.SingleWriter
                ),
        };

        try
        {
            await DecideAsync(new Questions(), os);
        }
        finally
        {
            held?.Dispose();
        }

        Assert.Equal("# comment\n", File.ReadAllText(First));
        Assert.Contains("was not added", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_read_only_file_is_a_warning()
    {
        Assert.SkipWhen(Environment.UserName == "root", "root writes everywhere.");
        Write(First, "# comment\n");
        File.SetAttributes(First, FileAttributes.ReadOnly);
        try
        {
            await DecideAsync(new Questions());
        }
        finally
        {
            File.SetAttributes(First, FileAttributes.Normal);
        }

        Assert.Equal("# comment\n", File.ReadAllText(First));
        Assert.Single(_log.Warnings);
    }

    /// <summary>A file of its longest size is read, and a line that would make it longer is not written.</summary>
    [Fact]
    public async Task A_full_file_gets_no_line()
    {
        Write(First, "#" + new string('x', KnownHostsFile.Longest - 2) + "\n");

        await DecideAsync(new Questions());

        Assert.Equal(KnownHostsFile.Longest, new FileInfo(First).Length);
        Assert.Single(_log.Warnings);
    }

    [Fact]
    public async Task A_file_over_its_bound_ends_the_attempt()
    {
        Write(First, _good + new string('\n', KnownHostsFile.Longest));

        await AssertUnreadableAsync(First);
    }

    [Fact]
    public async Task A_folder_in_place_of_a_file_ends_the_attempt()
    {
        Directory.CreateDirectory(Second);

        await AssertUnreadableAsync(Second);
    }

    [Fact]
    public async Task A_file_the_account_may_not_read_ends_the_attempt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        Assert.SkipWhen(Environment.UserName == "root", "root reads everything.");
        File.WriteAllText(Second, _good);
#pragma warning disable CA1416 // Skipped on Windows.
        File.SetUnixFileMode(Second, UnixFileMode.None);
#pragma warning restore CA1416

        await AssertUnreadableAsync(Second);
    }

    /// <summary>Another program that keeps the file to itself can be writing a revocation.</summary>
    [Fact]
    public async Task A_held_file_ends_the_attempt()
    {
        Write(First, _good);
        using var held = new FileStream(First, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await AssertUnreadableAsync(First);
    }

    /// <summary>
    /// A program cuts the file and writes it again while we read. What is there in between lacks the
    /// line that revokes the key.
    /// </summary>
    [Fact]
    public async Task A_revocation_is_not_missed_in_a_file_that_is_being_rewritten()
    {
        var padding = new string('#', 600_000);
        var revoked = $"{_good}\n{padding}\n@revoked river {MockKeys.P256.Line}\n";
        Write(First, revoked);
        var steps = new Queue<Action>([
            () => Write(First, _good + "\n"),
            () => Write(First, revoked),
        ]);
        SteadyFile.PartRead.Value = () =>
        {
            if (steps.TryDequeue(out var step))
            {
                step();
            }
        };

        var e = await FailAsync(new Questions());

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
    }

    /// <summary>
    /// Our lock does not stop a program that puts another file at the path. Windows does not let it.
    /// </summary>
    [Fact]
    public async Task A_file_replaced_under_our_lock_is_judged_anew()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps an open file at its path.");
        Write(First, "# comment\n");
        var revoked = $"@revoked river {MockKeys.P256.Line}\n";
        File.WriteAllText(_folder.File("new"), revoked);
        var os = new WatchedFiles
        {
            Appending = () =>
                SteadyFile.PartRead.Value = () =>
                {
                    if (File.Exists(_folder.File("new")))
                    {
                        File.Move(_folder.File("new"), First, overwrite: true);
                    }
                },
        };

        var e = await FailAsync(new Questions(), os);

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
        Assert.Equal(revoked, File.ReadAllText(First));
    }

    /// <summary>A writer that is soon done costs no login.</summary>
    [Fact]
    public async Task A_file_held_for_a_moment_is_read()
    {
        Write(First, _good);
        var tries = 0;
        var os = new WatchedFiles
        {
            Reading = () =>
            {
                if (++tries < 3)
                {
                    throw PassThroughTraits.Held();
                }
            },
        };

        await DecideAsync(new Questions(), os);

        // Three for the first file, one for the second.
        Assert.Equal(4, tries);
    }

    [Theory]
    [InlineData("FFFE")]
    [InlineData("FEFF")]
    public async Task A_file_in_UTF_16_ends_the_attempt(string mark)
    {
        File.WriteAllBytes(Second, [.. Convert.FromHexString(mark), 0, 65]);

        await AssertUnreadableAsync(Second);
    }

    [Fact]
    public async Task A_UTF_8_mark_does_not_hide_the_first_line()
    {
        File.WriteAllBytes(Second, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(_good)]);
        var questions = new Questions();

        await DecideAsync(questions);

        Assert.Empty(questions.Asked);
    }

    [Fact]
    public async Task A_path_below_a_file_leads_to_no_file()
    {
        File.WriteAllText(_folder.File("ssh"), "");

        await DecideAsync(new Questions());

        Assert.Contains("was not added", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_symbolic_link_stays_one()
    {
        var real = _folder.File("real");
        File.WriteAllText(real, "# comment\n");
        Directory.CreateDirectory(Path.GetDirectoryName(First)!);
        Links.ToFile(First, real);

        await DecideAsync(new Questions());

        Assert.Equal(real, new FileInfo(First).LinkTarget);
        Assert.Equal($"# comment\n{_good}\n", File.ReadAllText(real));
    }

    [Fact]
    public async Task A_new_file_is_the_owners_and_an_existing_one_keeps_its_permissions()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
#pragma warning disable CA1416 // Skipped on Windows.
        const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await DecideAsync(new Questions());
        Assert.Equal(Owner, File.GetUnixFileMode(First));
        Assert.Equal(
            Owner | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(First)!)
        );

        const UnixFileMode Shared = Owner | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.WriteAllText(First, "");
        File.SetUnixFileMode(First, Shared);
        await DecideAsync(new Questions());
        Assert.Equal(Shared, File.GetUnixFileMode(First));
        Assert.Equal(_good + "\n", File.ReadAllText(First));
#pragma warning restore CA1416
    }

    /// <summary>The user, or the whole program, can end while a question is open.</summary>
    [Fact]
    public async Task Canceling_ends_a_question_that_ignores_it()
    {
        using var cancel = new CancellationTokenSource();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<SshTrust>();
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                asked.SetResult();
                return new(never.Task);
            },
        };

        var deciding = Decision(questions).DecideAsync(new(MockKeys.P256), cancel.Token);
        await asked.Task.Bounded();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deciding.Bounded());
        Assert.False(File.Exists(First));
    }

    /// <summary>A file of the longest size, with one line for each host.</summary>
    [Theory]
    [InlineData("|1|")]
    [InlineData("other.example")]
    [InlineData("*.other.example,!mock*")]
    public async Task A_file_of_the_longest_size_is_searched(string names)
    {
        var host = new string('a', 253);
        names = names == "|1|" ? new KnownHostsName("other", 22).Write(hashed: true) : names;
        var line = $"@revoked {names} {MockKeys.P256.Line}\n";
        Write(Second, string.Concat(Enumerable.Repeat(line, KnownHostsFile.Longest / line.Length)));

        await DecideAsync(new Questions(), host: host);

        Assert.Equal($"{host} {MockKeys.P256.Line}\n", File.ReadAllText(First));
    }

    [Fact]
    public async Task The_types_of_usable_known_keys_come_first_in_the_offer()
    {
        Write(
            First,
            $"""
            river {MockKeys.Any("ssh-ed25519", [1])}
            @revoked river {MockKeys.P256.Line}
            @cert-authority river {MockKeys.P256.Line}
            other {MockKeys.P256.Line}
            river {MockKeys.Rsa(1_024)}
            river ecdsa-sha2-nistp256 damaged
            """
        );
        File.WriteAllText(Second, $"river {MockKeys.P521.Line}\nriver {MockKeys.P384.Line}");

        var strict = await Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded();
        var weak = await Decision(new Questions(), allowWeak: true)
            .OfferAsync(CancellationToken.None)
            .Bounded();

        Assert.Equal(
            ["ecdsa-sha2-nistp384", "ecdsa-sha2-nistp521", "ssh-ed25519"],
            Plain(strict).Take(3)
        );
        Assert.Equal("rsa-sha2-512", Plain(weak).ElementAt(2));

        // The authority adds the certificate forms.
        static IEnumerable<string> Plain(Offers offers) =>
            offers.HostKeys.Where(name => !Certificate.IsName(name));
    }

    [Fact]
    public async Task An_unreadable_file_ends_the_offer()
    {
        Directory.CreateDirectory(Second);

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded()
        );

        Assert.Equal(SshFailure.KnownHostsUnreadable, e.Failure);
    }

    private async Task AssertUnreadableAsync(string path)
    {
        var questions = new Questions();

        var e = await FailAsync(questions);

        Assert.Equal((SshFailure.KnownHostsUnreadable, path), (e.Failure, e.FilePath));
        Assert.Empty(questions.Asked);
    }

    private Task<SshException> FailAsync(Questions questions, OsTraits? os = null) =>
        Assert.ThrowsAsync<SshException>(() => DecideAsync(questions, os));

    private Task DecideAsync(Questions questions, OsTraits? os = null, string host = "river") =>
        Decision(questions, os, host)
            .DecideAsync(new(MockKeys.P256), CancellationToken.None)
            .Bounded();

    private HostKeyDecision Decision(
        Questions questions,
        OsTraits? os = null,
        string host = "river",
        bool allowWeak = false
    ) =>
        new(
            new SshTarget(host, "someone") { KnownHosts = [First, Second], AllowWeak = allowWeak },
            questions,
            _log,
            os ?? OsTraits.Current,
            TimeProvider.System
        );

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
