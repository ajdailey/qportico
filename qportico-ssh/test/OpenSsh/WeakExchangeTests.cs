using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// Weak algorithms against the system's OpenSSH, set up to accept them. A system can build it without
/// some; the tests try the others and then skip with the names.
/// </summary>
public sealed class WeakExchangeTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Every_weak_algorithm_leads_to_an_accepted_service()
    {
        OpenSshHost.SkipWhereMissing();
        var (options, unknown) = await WeakServer.FindOptionsAsync();
        await using var host = await StartAsync(2_048, options);
        var tried = Interop.EachWeak().Where(each => !unknown.Contains(each.Name)).ToList();

        foreach (var (name, offers) in tried)
        {
            // CBC with each kind of MAC: the encrypted one needs the strict exchange, which it has.
            string[][] macs = name.EndsWith("-cbc", StringComparison.Ordinal)
                ?
                [
                    ["hmac-sha2-256"],
                    ["hmac-sha2-512-etm@openssh.com"],
                ]
                :
                [
                    [.. offers.Macs],
                ];
            foreach (var each in macs)
            {
                var result = await Interop.ConnectAsync(host.Port, offers with { Macs = each });

                Assert.Equal([name], result.Weak.Select(weakness => weakness.Name));
            }
        }

        Assert.SkipWhen(unknown.Count > 0, $"This sshd has no {string.Join(", ", unknown)}.");
        Assert.Equal(7, tried.Count);
    }

    /// <summary>The same server has everything good too.</summary>
    [Fact]
    public async Task Nothing_weak_is_used_when_the_host_has_something_better()
    {
        OpenSshHost.SkipWhereMissing();
        var (options, _) = await WeakServer.FindOptionsAsync();
        await using var host = await StartAsync(1_024, options);

        var result = await Interop.ConnectAsync(host.Port, Offers.Create(allowWeak: true));

        Assert.Empty(result.Weak);
        Assert.Equal("ssh-ed25519", result.HostKey.Type);
    }

    [Fact]
    public async Task A_host_with_nothing_better_needs_the_setting()
    {
        OpenSshHost.SkipWhereMissing();
        var (_, unknown) = await WeakServer.FindOptionsAsync();
        Assert.SkipWhen(unknown.Count > 0, $"This sshd has no {string.Join(", ", unknown)}.");
        await using var host = await StartAsync(
            1_024,
            "KexAlgorithms diffie-hellman-group1-sha1",
            "HostKeyAlgorithms ssh-rsa",
            "Ciphers 3des-cbc",
            "MACs hmac-sha1"
        );

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            Interop.ConnectAsync(host.Port, new Offers())
        );
        var result = await Interop.ConnectAsync(host.Port, Offers.Create(allowWeak: true));

        Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
        Assert.Equal(SshAlgorithmKind.KeyExchange, failure.Mismatch!.Kind);
        Assert.Equal(["diffie-hellman-group1-sha1"], failure.Mismatch.Offered);
        Assert.True(failure.Mismatch.WeakWouldHelp);
        Assert.Equal(
            ["diffie-hellman-group1-sha1", "ssh-rsa", "3des-cbc", "hmac-sha1", "1024"],
            result.Weak.Select(weakness => weakness.Name)
        );
    }

    [Fact]
    public async Task A_short_host_key_alone_needs_the_setting()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await StartAsync(1_024, "HostKeyAlgorithms rsa-sha2-256");

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            Interop.ConnectAsync(host.Port, new Offers())
        );
        var result = await Interop.ConnectAsync(host.Port, Offers.Create(allowWeak: true));

        Assert.Equal(SshAlgorithmKind.HostKeySize, failure.Mismatch!.Kind);
        Assert.Equal(["1024"], failure.Mismatch.Offered);
        Assert.True(failure.Mismatch.WeakWouldHelp);
        Assert.Equal(["1024"], result.Weak.Select(weakness => weakness.Name));
    }

    private async Task<OpenSshHost> StartAsync(int rsaBits, params string[] options)
    {
        var path = _folder.File("rsa");
        await Tool.RunAsync(
            "ssh-keygen",
            ["-q", "-t", "rsa", "-b", $"{rsaBits}", "-N", "", "-C", "test", "-f", path]
        );
        return await OpenSshHost.StartAsync(
            _folder.File("host"),
            [.. options, .. await WeakServer.FindSettingsAsync(), $"HostKey \"{path}\""]
        );
    }
}
