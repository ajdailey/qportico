using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// <c>HostKeyAlias</c> and <c>RevokedHostKeys</c> in the system's <c>ssh</c> beside our settings. Neither logs in.
/// Where the two differ, ours refuses.
/// </summary>
public sealed class HostKeySettingsComparisonTests : IDisposable
{
    private const string _trusted = "trusted";
    private const string _refused = "refused";

    private readonly TemporaryFolder _folder = new();

    private string Known => _folder.File("known");

    private string Revoked => _folder.File("revoked");

    private string HostKey => Path.Combine(_folder.File("host"), "host_key.pub");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_name_for_the_key()
    {
        await using var host = await StartAsync();

        await CompareAsync("farm {KEY}", _trusted, _trusted);
        await CompareAsync("[farm]:{PORT} {KEY}", _refused, _refused);
        await CompareAsync("[localhost]:{PORT} {KEY}", _refused, _refused);
        await CompareAsync("farm {KEY}\n@revoked farm {KEY}", _refused, _refused);
        await CompareAsync("farm {KEY}\n@revoked [localhost]:{PORT} {KEY}", _trusted, _refused);

        async Task CompareAsync(string lines, string ssh, string ours)
        {
            await WriteAsync(Known, lines, host.Port);
            Assert.Equal(
                (ssh, ours),
                (
                    await SshAsync(host.Port, "HostKeyAlias=Farm"),
                    await OursAsync(Target(host) with { KeyName = "Farm" })
                )
            );
        }
    }

    [Fact]
    public async Task The_file_of_revoked_keys()
    {
        await using var host = await StartAsync();
        await WriteAsync(Known, "[localhost]:{PORT} {KEY}", host.Port);

        await CompareAsync(null, _refused);
        await CompareAsync("", _trusted);
        await CompareAsync("# comment\n\n", _trusted);
        await CompareAsync("{KEY}", _refused);
        await CompareAsync("# comment\r\n{KEY} mock\r\n", _refused);
        await CompareAsync("garbage", _refused);
        await CompareAsync("no-pty {KEY}", _refused);

        // A binary list of another key: ssh reads it, and we refuse what we cannot read.
        var other = _folder.File("other");
        await Tool.GenerateKeyAsync(other, "");
        await Tool.RunAsync("ssh-keygen", ["-q", "-k", "-f", Revoked, other + ".pub"]);
        Assert.Equal((_trusted, _refused), await BothAsync());

        async Task CompareAsync(string? text, string both)
        {
            File.Delete(Revoked);
            if (text is not null)
            {
                await WriteAsync(Revoked, text, host.Port);
            }
            Assert.Equal((both, both), await BothAsync());
        }

        async Task<(string, string)> BothAsync() =>
            (
                await SshAsync(host.Port, $"RevokedHostKeys={Revoked}"),
                await OursAsync(Target(host) with { RevokedKeys = Revoked })
            );
    }

    private async Task<OpenSshHost> StartAsync()
    {
        await KnownHostsComparisonTests.SkipOtherVersionsAsync();
        return await OpenSshHost.StartAsync(_folder.File("host"));
    }

    private async Task WriteAsync(string path, string text, int port)
    {
        var key = (await File.ReadAllTextAsync(HostKey, CancellationToken.None)).Trim();
        await File.WriteAllTextAsync(
            path,
            text.Replace("{PORT}", $"{port}", StringComparison.Ordinal)
                .Replace("{KEY}", key, StringComparison.Ordinal),
            CancellationToken.None
        );
    }

    /// <summary>It reads no configuration, key or agent of the account, and ends before a login.</summary>
    private async Task<string> SshAsync(int port, string setting)
    {
        List<string> arguments = ["-F", "none", "-p", $"{port}"];
        foreach (
            var each in (string[])
                [
                    setting,
                    $"UserKnownHostsFile={Known}",
                    "GlobalKnownHostsFile=none",
                    "StrictHostKeyChecking=yes",
                    "UpdateHostKeys=no",
                    "PreferredAuthentications=none",
                    "IdentityFile=none",
                    "IdentityAgent=none",
                    "BatchMode=yes",
                    "AddressFamily=inet",
                    "HostKeyAlgorithms=ssh-ed25519",
                ]
        )
        {
            arguments.AddRange("-o", each);
        }
        arguments.AddRange("localhost", "true");
        var (_, _, errors) = await Tool.TryAsync("ssh", [.. arguments]);
        return errors.Contains("Permission denied", StringComparison.Ordinal) ? _trusted
            : errors.Contains("verification failed", StringComparison.Ordinal) ? _refused
            : errors;
    }

    private SshTarget Target(OpenSshHost host) =>
        new("localhost", "mock", host.Port) { KnownHosts = [Known], KnownHostsOnly = true };

    private async Task<string> OursAsync(SshTarget target)
    {
        var line = await File.ReadAllTextAsync(HostKey, CancellationToken.None);
        var key = PublicKey.Parse(Convert.FromBase64String(line.Split(' ')[1]));
        var decision = new HostKeyDecision(
            target,
            new Questions(),
            new TestLog(),
            OsTraits.Current,
            TimeProvider.System
        );
        try
        {
            await decision.DecideAsync(new(key), CancellationToken.None).Bounded();
            return _trusted;
        }
        catch (SshException)
        {
            return _refused;
        }
    }
}
