using System.Globalization;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// The key exchange against OpenSSH. <c>QPORTICO_SSH_PORT</c> names the loopback
/// port of a throwaway server to use instead of the system's, and <c>QPORTICO_SSH_RECORD</c> a
/// folder for new recordings; <c>TESTING.md</c> has the steps.
/// </summary>
public sealed class ExchangeTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Every_algorithm_leads_to_an_accepted_service()
    {
        await using var host = await StartAsync();

        var missing = await Interop.TryAsync(host.Port, Interop.Each());

        // The two names came with OpenSSH 9.9, and stay unknown to an older one.
        string[] newer = ["mlkem768x25519-sha256", "sntrup761x25519-sha512"];
        Assert.Empty(missing.Except(newer));
        TestContext.Current.TestOutputHelper?.WriteLine($"Not there: {string.Join(' ', missing)}");
        if (host.Own is null)
        {
            Assert.Empty(missing);
        }
    }

    [Fact]
    public async Task The_strict_exchange_is_used_and_a_known_key_type_is_shown()
    {
        await using var host = await StartAsync();

        var result = await Interop.ConnectAsync(host.Port, new Offers());
        Assert.True(result.Algorithms.Strict);
        Assert.Equal("ssh-ed25519", result.HostKey.Type);

        result = await Interop.ConnectAsync(host.Port, Offers.Create(knownTypes: "ssh-rsa"));
        Assert.Equal("ssh-rsa", result.HostKey.Type);
        Assert.Equal("rsa-sha2-512", result.Algorithms.HostKey);
    }

    [Fact]
    public async Task Recordings_are_made_on_request()
    {
        var folder = Environment.GetEnvironmentVariable("QPORTICO_SSH_RECORD");
        Assert.SkipWhen(folder is null, "QPORTICO_SSH_RECORD names no folder.");
        folder = Path.GetFullPath(folder!);
        Assert.True(Directory.Exists(folder), $"There is no folder {folder}.");
        await using var host = await StartAsync();
        const string sha256 = "hmac-sha2-256";
        const string sha512 = "hmac-sha2-512";
        const string etm = "-etm@openssh.com";
        (string KeyExchange, string HostKey, string Cipher, string? Mac)[] all =
        [
            ("mlkem768x25519-sha256", "ssh-ed25519", "aes256-gcm@openssh.com", null),
            ("sntrup761x25519-sha512", "rsa-sha2-512", "aes128-gcm@openssh.com", null),
            (
                "sntrup761x25519-sha512@openssh.com",
                "ecdsa-sha2-nistp256",
                "aes256-ctr",
                sha256 + etm
            ),
            ("curve25519-sha256", "ssh-ed25519", "aes128-ctr", sha512 + etm),
            ("curve25519-sha256@libssh.org", "ecdsa-sha2-nistp384", "aes256-ctr", sha256),
            ("ecdh-sha2-nistp256", "rsa-sha2-256", "aes128-ctr", sha512),
            ("ecdh-sha2-nistp384", "ecdsa-sha2-nistp521", "chacha20-poly1305@openssh.com", null),
            ("ecdh-sha2-nistp521", "ecdsa-sha2-nistp256", "aes256-gcm@openssh.com", null),
            (
                "diffie-hellman-group16-sha512",
                "rsa-sha2-512",
                "chacha20-poly1305@openssh.com",
                null
            ),
            ("diffie-hellman-group14-sha256", "ssh-ed25519", "aes256-ctr", sha256 + etm),
            // The weak ones, which need a server set up for them.
            ("diffie-hellman-group14-sha1", "ssh-rsa", "aes256-cbc", "hmac-sha1"),
            ("diffie-hellman-group1-sha1", "ssh-rsa", "3des-cbc", "hmac-sha1"),
            ("ecdh-sha2-nistp256", "ssh-rsa", "aes128-cbc", sha512 + etm),
        ];
        foreach (var (keyExchange, hostKey, cipher, mac) in all)
        {
            var path = Path.Combine(folder, $"{FileName(keyExchange, cipher)}.json");
            try
            {
                await Recording.MakeAsync(host.Port, path, keyExchange, hostKey, cipher, mac);
            }
            catch (SshException e) when (e.Failure == SshFailure.NoCommonAlgorithm)
            {
                // An older host does not have it.
            }
        }
    }

    /// <summary>A CBC cipher is in the name, because its key exchange can have a file of its own.</summary>
    private static string FileName(string keyExchange, string cipher) =>
        (
            cipher.EndsWith("-cbc", StringComparison.Ordinal)
                ? $"{keyExchange}-{cipher}"
                : keyExchange
        ).Replace('@', '-');

    private async Task<Server> StartAsync()
    {
        if (Environment.GetEnvironmentVariable("QPORTICO_SSH_PORT") is { } port)
        {
            return new Server(int.Parse(port, CultureInfo.InvariantCulture), null);
        }
        OpenSshHost.SkipWhereMissing();
        // The weak ones are for the recordings; the other tests do not offer them.
        var (all, _) = await WeakServer.FindOptionsAsync(
            "diffie-hellman-group14-sha256",
            "diffie-hellman-group16-sha512"
        );
        List<string> options = [.. all, .. await WeakServer.FindSettingsAsync()];
        string[] types = ["ecdsa -b 256", "ecdsa -b 384", "ecdsa -b 521", "rsa -b 2048"];
        foreach (var type in types)
        {
            var path = _folder.File(type.Replace(" ", ""));
            await Tool.RunAsync(
                "ssh-keygen",
                ["-q", "-t", .. type.Split(' '), "-N", "", "-C", "test", "-f", path]
            );
            options.Add($"HostKey \"{path}\"");
        }
#pragma warning disable CA2000 // The server that is returned owns it.
        var host = await OpenSshHost.StartAsync(_folder.File("host"), [.. options]);
#pragma warning restore CA2000
        return new Server(host.Port, host);
    }

    private sealed record Server(int Port, OpenSshHost? Own) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Own?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
