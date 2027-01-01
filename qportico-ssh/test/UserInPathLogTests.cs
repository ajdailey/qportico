using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests;

/// <summary>The files of the configuration can have the name of the host's user, and a line of the log must not.</summary>
public sealed class UserInPathLogTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();

    public static TheoryData<string, bool> Logins
    {
        get
        {
            var data = new TheoryData<string, bool> { { "ann", false }, { "ann", true } };
            if (OsTraits.Current.IsFileName("me:flagword"))
            {
                data.Add("me:flagword", false);
                data.Add("me:flagword", true);
            }
            return data;
        }
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>A missing key, one that is none, certificates and damaged known hosts, for a host and a jump host.</summary>
    [Theory]
    [MemberData(nameof(Logins))]
    public async Task No_line_has_the_name(string user, bool isJump)
    {
        foreach (var name in (string[])["damaged", "certificate", "hosts", "shared"])
        {
            File.WriteAllText(_folder.File($"{user}_{name}"), "|1|mock mock mock\n");
        }
        // Certificates are read for a key that can be used.
        KeyFiles.Write(_folder.File($"{user}_key"), PemFiles.Create("nistP256", "pkcs8").Text);
        await using var host = new ManagedHost();
        var target = await Read(
            user,
            host.Port,
            "IdentityFile %r_key",
            "IdentityFile %r_missing",
            "IdentityFile %r_damaged",
            "CertificateFile %r_certificate",
            "UserKnownHostsFile %r_hosts",
            "GlobalKnownHostsFile %r_shared"
        );

        await Connect(
            isJump
                ? new SshTarget("destination.invalid", "bob")
                {
                    KnownHosts = [],
                    LogMask = target.LogMask,
                    Route = new SshJump(target with { LogMask = null }),
                }
                : target
        );

        foreach (var name in (string[])["missing", "damaged", "certificate", "hosts", "shared"])
        {
            Assert.Contains(_log.Lines, line =>
                line.Contains($"%r_{name}", StringComparison.Ordinal)
            );
        }
        Check(user);
    }

    /// <summary>A line has the first 500 characters of a path. The cut goes through the name at each place.</summary>
    [Fact]
    public async Task No_cut_shows_a_part_of_the_name()
    {
        Assert.SkipUnless(
            OsTraits.Current.IsFileName("me:flagword"),
            "No file name on this system"
        );
        await using var host = new ManagedHost();
        var start = _folder.File("").Length;
        var lines = Enumerable
            .Range(485, 16)
            .Select(length =>
                $"IdentityFile {new string('x', 200)}/{new string('y', length - start - 202)}/%r_key"
            );
        await Connect(await Read("me:flagword", host.Port, [.. lines]));

        Assert.Equal(16, _log.Lines.Count(line => line.Contains("xxx", StringComparison.Ordinal)));
        Assert.DoesNotContain(_log.Lines, line =>
            line.Contains("/m", StringComparison.Ordinal)
            && line.Contains("xxx", StringComparison.Ordinal)
        );
        Check("me:flagword");
    }

    private void Check(string user)
    {
        string[] parts = user == "ann" ? ["ann_"] : ["me:", "flag"];
        Assert.DoesNotContain(_log.Lines, line =>
            parts.Any(part => line.Contains(part, StringComparison.Ordinal))
        );
    }

    private async Task Connect(SshTarget target)
    {
        await using var workers = new TestWorkers(_log);
        try
        {
            await using var connection = await new SshConnector(_log, workers.Workers).ConnectAsync(
                target,
                new Questions { Passwords = ["right"] },
                CancellationToken.None
            );
        }
        catch (SshException)
        {
            // The destination behind the jump host is not there.
            Assert.IsType<SshJump>(target.Route);
        }
    }

    /// <summary>Reads settings as the program does. A relative path starts in the folder of the test.</summary>
    private async Task<SshTarget> Read(string user, int port, params string[] lines)
    {
        var mask = new UserNameMask();
        var config = await HostConfig.ReadAsync(
            new ConfigQuery("127.0.0.1", _folder.Path, "local")
            {
                User = user,
                UserFile = _folder.File("config"),
                LogMask = mask,
            },
            new OneFile(
                string.Join(
                    '\n',
                    lines.Select(line => line.Replace("File ", "File ~/", StringComparison.Ordinal))
                )
            ),
            CancellationToken.None
        );
        return new SshTarget(config.Host, user, port)
        {
            Credentials =
            [
                .. config.IdentityFiles!.Select(file => new SshKeyFileCredential(file.Value)),
                new SshPasswordCredential(),
            ],
            Certificates = [.. config.CertificateFiles.Select(file => file.Value)],
            KnownHosts = config.UserKnownHosts?.Value ?? [],
            SharedKnownHosts = config.GlobalKnownHosts?.Value ?? [],
            Timeout = TestSettings.Bound,
            LogMask = mask,
        };
    }

    private sealed class OneFile(string text) : IConfigFiles
    {
        public Task<string?> ReadAsync(string path, CancellationToken cancel) =>
            Task.FromResult<string?>(text);

        public IReadOnlyList<string> Find(string pattern, CancellationToken cancel) => [];
    }
}
