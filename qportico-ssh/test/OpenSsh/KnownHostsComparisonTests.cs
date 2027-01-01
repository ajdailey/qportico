using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// The verdict of the system's <c>ssh</c> beside ours, for the same server and known-hosts file. Neither logs in.
/// Each case where the two differ is one we decided on; ours is never the one that trusts without the user, except
/// for patterns and letter case in the names of a certificate.
/// </summary>
public sealed class KnownHostsComparisonTests : IDisposable
{
    private const string _trusted = "trusted";
    private const string _revoked = "HostKeyRevoked";
    private const string _damaged = "KnownHostsUnreadable";
    private const string _usual = "usual question";
    private const string _refused = "refused";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>In the lines, CA is the authority, KEY the host's key, CERT its certificate and PORT the port.</summary>
    [Fact]
    public async Task Lines_about_authorities()
    {
        await using var host = await StartAsync("localhost", "-1h:+1h");
        await CompareAsync(host, "@cert-authority [localhost]:{PORT} {CA}", _trusted, _trusted);
        await CompareAsync(host, "@cert-authority * {CA}", _trusted, _trusted);
        await CompareAsync(host, "@cert-authority localhost {CA}", _trusted, "OtherPort");
        // Both compare an exclusion with the name and its port.
        await CompareAsync(host, "@cert-authority *,!localhost {CA}", _trusted, _trusted);
        const string known = "@cert-authority * {CA}\n";
        await CompareAsync(host, known + "@revoked [localhost]:{PORT} {CA}", _revoked, _revoked);
        await CompareAsync(host, known + "@revoked localhost {CA}", _trusted, _revoked);
        await CompareAsync(host, known + "@revoked * {KEY}", _revoked, _revoked);
        await CompareAsync(host, known + "@revoked * {CERT}", _revoked, _damaged);
        await CompareAsync(host, known + "@revoked * ssh-ed25519 AAAA", _trusted, _damaged);
        await CompareAsync(host, known + "@REVOKED * {KEY}", _trusted, _damaged);
        await CompareAsync(host, known + "@revoked* {KEY}", _trusted, _damaged);
        await CompareAsync(host, known + "@revoke * {KEY}", _trusted, _damaged);
    }

    [Theory]
    [InlineData("*", "-1h:+1h", _trusted)]
    [InlineData("local?ost", "-1h:+1h", _trusted)]
    [InlineData("LOCALHOST", "-1h:+1h", _trusted)]
    [InlineData("lake", "-1h:+1h", "OtherName")]
    [InlineData("localhost", "-2h:-1h", "OutsideValidity")]
    public async Task Names_and_times_that_ssh_refuses(string names, string validity, string ours)
    {
        await using var host = await StartAsync(names, validity);

        await CompareAsync(host, "@cert-authority * {CA}", _refused, ours);
    }

    /// <summary>A certificate without names is for every host to <c>ssh</c>, and for none to us.</summary>
    [Fact]
    public async Task A_certificate_without_names()
    {
        await using var host = await StartAsync("", "-1h:+1h");

        await CompareAsync(host, "@cert-authority * {CA}", _trusted, "OtherName");
    }

    /// <summary>Its numbers count by their value, with zeros in front of them too.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task An_RSA_key_is_its_numbers(int exponentZeros, int modulusZeros)
    {
        await SkipOtherVersionsAsync();
        var folder = _folder.File("host");
        var file = Path.Combine(folder, "host_rsa");
        await using var host = await OpenSshHost.StartAsync(
            folder,
            () => CreateRsaAsync(file),
            $"HostKey \"{file}\""
        );
        var blob = Convert.FromBase64String(Fields(file + ".pub")[1]);
        var line = Rewrite(blob, exponentZeros, modulusZeros);

        foreach (
            var (names, verdict) in new[]
            {
                ("@revoked *", _revoked),
                ($"[localhost]:{host.Port}", _trusted),
            }
        )
        {
            var known = Write($"{names} {line}");
            Assert.Equal(verdict, await SshAsync(host.Port, known, "rsa-sha2-512"));
            Assert.Equal(verdict, await OursAsync(host.Port, known, new(PublicKey.Parse(blob))));
        }
    }

    [Fact]
    public async Task An_RSA_authority_is_its_numbers()
    {
        await SkipOtherVersionsAsync();
        await CreateRsaAsync(AuthorityFile);
        await using var host = await SignAsync("localhost", "-1h:+1h");
        var blob = Convert.FromBase64String(Fields(AuthorityFile + ".pub")[1]);

        await CompareAsync(host, $"@cert-authority * {Rewrite(blob, 1, 1)}", _trusted, _trusted);
    }

    private static Task<string> CreateRsaAsync(string file) =>
        Tool.RunAsync("ssh-keygen", ["-q", "-t", "rsa", "-b", "2048", "-N", "", "-f", file]);

    /// <summary>
    /// With its own order of algorithms <c>ssh</c> takes a changed key under a certificate of an authority for
    /// every host. <c>CertificateTests</c> has our login.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_key_with_a_certificate(bool isOldRevoked)
    {
        await using var host = await StartAsync("localhost", "-1h:+1h");
        var old = _folder.File("old");
        await Tool.GenerateKeyAsync(old, "");
        var line = Key(old + ".pub");
        var known = Write(
            $"@cert-authority * {Key(AuthorityFile + ".pub")}\n[localhost]:{host.Port} {line}"
                + (isOldRevoked ? $"\n@revoked * {line}" : "")
        );

        Assert.Equal(_trusted, await SshAsync(host.Port, known, algorithms: null));
    }

    /// <summary>Returns the type and key of a line, with zeros in front of the numbers.</summary>
    private static string Rewrite(byte[] blob, int exponentZeros, int modulusZeros)
    {
        var reader = new WireReader(blob);
        reader.ReadName();
        byte[] exponent = [.. new byte[exponentZeros], .. reader.ReadString()];
        byte[] modulus = [.. new byte[modulusZeros], .. reader.ReadString()];
        return "ssh-rsa "
            + Convert.ToBase64String(Wired.Strings("ssh-rsa"u8.ToArray(), exponent, modulus));
    }

    /// <summary>Later releases compare the names of a certificate in another way.</summary>
    internal static async Task SkipOtherVersionsAsync()
    {
        OpenSshHost.SkipWhereMissing();
        var (_, _, version) = await Tool.TryAsync("ssh", ["-V"]);
        Assert.SkipUnless(
            version.StartsWith("OpenSSH_9.6", StringComparison.Ordinal),
            $"The comparison is with OpenSSH 9.6, and this is {version}"
        );
    }

    private string AuthorityFile => _folder.File("authority");

    private string HostFile(string name) => Path.Combine(_folder.File("host"), name);

    private async Task<OpenSshHost> StartAsync(string names, string validity)
    {
        await SkipOtherVersionsAsync();
        await Tool.GenerateKeyAsync(AuthorityFile, "");
        return await SignAsync(names, validity);
    }

    /// <summary>Starts a server with a certificate of the authority.</summary>
    private Task<OpenSshHost> SignAsync(string names, string validity) =>
        OpenSshHost.StartAsync(
            _folder.File("host"),
            () =>
            {
                string[] principals = names.Length == 0 ? [] : ["-n", names];
                return Tool.RunAsync(
                    "ssh-keygen",
                    [
                        "-q",
                        "-s",
                        AuthorityFile,
                        "-h",
                        "-I",
                        "mock",
                        .. principals,
                        "-V",
                        validity,
                        HostFile("host_key.pub"),
                    ]
                );
            },
            $"HostCertificate \"{HostFile("host_key-cert.pub")}\""
        );

    private async Task CompareAsync(OpenSshHost host, string lines, string ssh, string ours)
    {
        var certificate = Certificate.Parse(
            Convert.FromBase64String(Fields(HostFile("host_key-cert.pub"))[1])
        );
        var known = Write(
            lines
                .Replace("{PORT}", $"{host.Port}", StringComparison.Ordinal)
                .Replace("{CA}", Key(AuthorityFile + ".pub"), StringComparison.Ordinal)
                .Replace("{KEY}", Key(HostFile("host_key.pub")), StringComparison.Ordinal)
                .Replace("{CERT}", Key(HostFile("host_key-cert.pub")), StringComparison.Ordinal)
        );

        var actual = (
            await SshAsync(host.Port, known, "ssh-ed25519-cert-v01@openssh.com,ssh-ed25519"),
            await OursAsync(host.Port, known, new(certificate.Key!, certificate))
        );

        Assert.Equal((ssh, ours), actual);
    }

    private string Write(string lines)
    {
        var known = _folder.File("known");
        File.WriteAllText(known, lines + "\n");
        return known;
    }

    private static string[] Fields(string file) => File.ReadAllText(file).Trim().Split(' ');

    private static string Key(string file) => string.Join(' ', Fields(file).Take(2));

    /// <summary>It reads no configuration, key or agent of the account, and ends before a login.</summary>
    private static async Task<string> SshAsync(int port, string known, string? algorithms)
    {
        string[] settings =
        [
            $"UserKnownHostsFile={known}",
            "GlobalKnownHostsFile=none",
            "StrictHostKeyChecking=yes",
            "UpdateHostKeys=no",
            "PreferredAuthentications=none",
            "IdentityFile=none",
            "IdentityAgent=none",
            "BatchMode=yes",
            "AddressFamily=inet",
            .. algorithms is null ? (string[])[] : [$"HostKeyAlgorithms={algorithms}"],
        ];
        List<string> arguments = ["-F", "none", "-p", $"{port}"];
        foreach (var setting in settings)
        {
            arguments.AddRange("-o", setting);
        }
        arguments.AddRange("localhost", "true");
        var (_, _, errors) = await Tool.TryAsync("ssh", [.. arguments]);
        return errors.Contains("Permission denied", StringComparison.Ordinal) ? _trusted
            : errors.Contains("REVOKED", StringComparison.OrdinalIgnoreCase) ? _revoked
            : errors.Contains("verification failed", StringComparison.Ordinal) ? _refused
            : errors;
    }

    private static async Task<string> OursAsync(int port, string known, HostIdentity identity)
    {
        string? asked = null;
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                asked = _usual;
                return ValueTask.FromResult(SshTrust.No);
            },
            TrustOther = warning =>
            {
                asked = $"{warning.Certificate}";
                return SshTrust.No;
            },
        };
        var decision = new HostKeyDecision(
            new SshTarget("localhost", "mock", port) { KnownHosts = [known] },
            questions,
            new TestLog(),
            OsTraits.Current,
            TimeProvider.System
        );
        try
        {
            await decision.DecideAsync(identity, CancellationToken.None).Bounded();
            return _trusted;
        }
        catch (SshException e)
        {
            return asked ?? $"{e.Failure}";
        }
    }
}
