using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>When a certificate makes a host trusted, and what its failure is worth.</summary>
public sealed class CertificateCheckTests : IDisposable
{
    private const long _now = 1_800_000_000;

    /// <summary>What stands before the text of a certificate in a line.</summary>
    private const string _certified = "ecdsa-sha2-nistp256-cert-v01@openssh.com ";

    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _authority = TestKey.Ecdsa();
    private readonly TestKey _other = TestKey.Ecdsa();

    private MockCertificate Mock => new(_key, _authority);

    public void Dispose()
    {
        _key.Dispose();
        _authority.Dispose();
        _other.Dispose();
    }

    [Fact]
    public void A_valid_certificate_makes_the_host_trusted()
    {
        var verdict = Judge(Mock, Authority());

        Assert.Equal((HostKeyState.Certified, null), (verdict.State, verdict.Problem));
        Assert.False(verdict.IsQuestion);
    }

    /// <summary>
    /// Each reason alone, and each with all the later ones: the first in the design's order is the one reported,
    /// and every one leads to the strong question.
    /// </summary>
    [Theory]
    [InlineData(SshCertificateProblem.UnknownAuthority, false)]
    [InlineData(SshCertificateProblem.UnknownAuthority, true)]
    [InlineData(SshCertificateProblem.OtherName, false)]
    [InlineData(SshCertificateProblem.OtherName, true)]
    [InlineData(SshCertificateProblem.OutsideValidity, false)]
    [InlineData(SshCertificateProblem.OutsideValidity, true)]
    [InlineData(SshCertificateProblem.UnsupportedCondition, false)]
    public void Each_failed_check_leads_to_the_strong_question(
        SshCertificateProblem problem,
        bool andLater
    )
    {
        bool Has(SshCertificateProblem each) => each == problem || (andLater && each > problem);
        var mock = Mock with
        {
            Principals = Has(SshCertificateProblem.OtherName) ? [Text("lake")] : [Text("river")],
            Before = Has(SshCertificateProblem.OutsideValidity) ? 1_000 : ulong.MaxValue,
            Options = Has(SshCertificateProblem.UnsupportedCondition) ? ["mock", "1"] : [],
        };
        var line = Authority(
            key: problem == SshCertificateProblem.UnknownAuthority ? _other.Blob : null
        );

        var verdict = Judge(mock, line);

        Assert.Equal(HostKeyState.Unexpected, verdict.State);
        Assert.Equal((problem, problem), (verdict.Problem, verdict.Warning.Certificate));
        Assert.Equal(Fingerprint(_key), verdict.Warning.Shown.Fingerprint);
    }

    /// <summary>The plain key's own line still counts, and so does one with another key.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_invalid_certificate_is_worth_its_plain_key(bool other)
    {
        var mock = Mock with { Before = 1_000 };

        var verdict = Judge(mock, Authority(), $"river {Line(other ? _other : _key)}");

        Assert.Equal(other ? HostKeyState.Changed : HostKeyState.Known, verdict.State);
        Assert.Equal(SshCertificateProblem.OutsideValidity, verdict.Problem);
    }

    /// <summary>A certificate is a reason to trust a new key, which is what it is for.</summary>
    [Fact]
    public void A_valid_certificate_counts_before_another_known_key() =>
        Assert.Equal(
            HostKeyState.Certified,
            Judge(Mock, $"river {Line(_other)}", Authority()).State
        );

    [Theory]
    [InlineData("key", true)]
    [InlineData("key", false)]
    [InlineData("authority", true)]
    [InlineData("authority", false)]
    public void A_revoked_key_or_authority_wins_over_everything(string which, bool valid)
    {
        var certificate = (valid ? Mock : Mock with { Before = 1_000, Principals = [] }).Parse();
        var revoked = $"@revoked * {Line(which == "key" ? _key : _authority)}";

        Assert.Equal(HostKeyState.Revoked, State(Authority(), $"river {Line(_key)}", revoked));
        // Also when the authority is no known one.
        Assert.Equal(HostKeyState.Revoked, State(revoked));

        HostKeyState State(params string[] lines) =>
            CertificateVerdict.At("river", 22, certificate, lines).State;
    }

    /// <summary>Such a line names no key that can be compared, so it must not be passed over.</summary>
    [Fact]
    public void A_line_that_revokes_a_certificate_ends_the_login_as_a_damaged_one()
    {
        var certificate = Mock.Parse();
        var line = "@revoked * " + _certified + Convert.ToBase64String(certificate.Blob.Span);

        Assert.Equal(
            HostKeyState.PerhapsRevoked,
            CertificateVerdict.At("river", 22, certificate, [Authority(), line]).State
        );
    }

    /// <summary>A plain key is not revoked by a line about an authority that did not sign it.</summary>
    [Fact]
    public void Another_revoked_key_does_not_matter() =>
        Assert.Equal(
            HostKeyState.Certified,
            Judge(Mock, Authority(), $"@revoked river {Line(_other)}").State
        );

    [Fact]
    public void A_damaged_revocation_stops_a_valid_certificate_too() =>
        Assert.Equal(
            HostKeyState.PerhapsRevoked,
            Judge(Mock, Authority(), "@revoked river ssh-ed25519 AAAA").State
        );

    [Theory]
    [InlineData("@cert-authority lake")]
    [InlineData("@cert-authority [river]:2222")]
    [InlineData("@cert-authority !river,*")]
    [InlineData("river")]
    public void Only_an_authority_for_this_host_and_port_counts(string prefix)
    {
        var verdict = Judge(Mock, $"{prefix} {Line(_authority)}");

        Assert.NotEqual(HostKeyState.Certified, verdict.State);
        Assert.Equal(SshCertificateProblem.UnknownAuthority, verdict.Problem);
    }

    [Theory]
    [InlineData("[river]:2222", true)]
    [InlineData("river", false)]
    public void The_authority_counts_for_its_port(string pattern, bool expected)
    {
        var verdict = JudgeAt("river", 2222, Mock, $"@cert-authority {pattern} {Line(_authority)}");

        Assert.Equal(expected, verdict.State == HostKeyState.Certified);
    }

    [Theory]
    [InlineData("river", "river", true)]
    [InlineData("RIVER", "river", true)]
    [InlineData("river", "RiVer", true)]
    [InlineData("r?ver", "river", true)]
    [InlineData("*.example", "river.example", true)]
    [InlineData("*", "river", true)]
    [InlineData("river.example", "river", false)]
    [InlineData("river", "river.example", false)]
    [InlineData("tita", "river", false)]
    [InlineData("river,lake", "river", false)]
    [InlineData("!lake", "river", false)]
    [InlineData("[river]:22", "river", false)]
    [InlineData("river ", "river", false)]
    [InlineData("river\0", "river", false)]
    [InlineData("", "river", false)]
    [InlineData("127.0.0.1", "127.0.0.1", true)]
    [InlineData("::1", "::1", true)]
    public void A_name_is_compared_as_the_user_gave_it(string principal, string host, bool expected)
    {
        var mock = Mock with { Principals = [Text("lake"), Text(principal)] };

        foreach (var port in new[] { 22, 2222 })
        {
            var name = port == 22 ? host : $"[{host}]:{port}";
            var verdict = JudgeAt(host, port, mock, $"@cert-authority {name} {Line(_authority)}");
            Assert.Equal(expected, verdict.State == HostKeyState.Certified);
        }
    }

    [Fact]
    public void A_certificate_without_names_is_for_nobody() =>
        Assert.Equal(
            SshCertificateProblem.OtherName,
            Judge(Mock with { Principals = [] }, Authority()).Problem
        );

    /// <summary>A certificate made to be slow says nothing, soon.</summary>
    [Fact]
    public void Names_that_take_too_long_do_not_match()
    {
        var slow = Text('*' + new string('a', 1_000) + 'b');
        var host = new string('a', 60_000);
        var mock = Mock with { Principals = [.. Enumerable.Repeat(slow, 30), Text("*")] };

        var verdict = JudgeAt(host, 22, mock, $"@cert-authority * {Line(_authority)}");

        Assert.Equal(SshCertificateProblem.OtherName, verdict.Problem);
    }

    [Theory]
    [InlineData(_now, _now + 1, true)]
    [InlineData(_now + 1, ulong.MaxValue, false)]
    [InlineData(0, _now, false)]
    public void The_clock_decides(ulong after, ulong before, bool expected) =>
        Assert.Equal(
            expected,
            Judge(Mock with { After = after, Before = before }, Authority()).State
                == HostKeyState.Certified
        );

    /// <summary>
    /// A byte changed anywhere is damage or a wrong signature. Only the name of a type can turn into one we do
    /// not know, which is no known authority.
    /// </summary>
    [Fact]
    public void No_changed_byte_is_believed()
    {
        var blob = (Mock with { Options = [], Extensions = ["a", "1"] }).Build();
        for (var i = 0; i < blob.Length; i++)
        {
            var changed = blob.ToArray();
            changed[i] ^= 1;
            Certificate certificate;
            try
            {
                certificate = Certificate.Parse(changed);
            }
            catch (ProtocolException)
            {
                // Damaged.
                continue;
            }
            try
            {
                Assert.Equal(
                    SshCertificateProblem.UnknownAuthority,
                    CertificateVerdict.At("river", 22, certificate, Authority()).Problem
                );
            }
            catch (ProtocolException)
            {
                // The signature is wrong.
            }
        }
    }

    /// <summary>The signature is judged before the role: nothing else in the certificate counts yet.</summary>
    [Fact]
    public void A_wrong_signature_or_role_ends_the_connection()
    {
        var user = Mock with { Role = (uint)CertificateRole.User };
        var forged = Mock with { AuthorityKey = _other.Blob };

        Assert.Contains("not for hosts", Fail(user), StringComparison.Ordinal);
        Assert.Contains("not for hosts", Fail(Mock with { Role = 0 }), StringComparison.Ordinal);
        Assert.Contains("signature", Fail(forged), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "not for hosts",
            Fail(forged with { Role = (uint)CertificateRole.User }),
            StringComparison.Ordinal
        );

        string Fail(MockCertificate mock) =>
            Assert.Throws<ProtocolException>(() => Check(mock.Parse())).Message;
    }

    /// <summary>
    /// An authority of a kind we refuse is no known one, also when a line names it, and never a reason to go on.
    /// </summary>
    [Theory]
    [InlineData("rsa-sha2-512", true)]
    [InlineData("rsa-sha2-256", true)]
    [InlineData("ssh-rsa", false)]
    public void An_RSA_authority_must_not_sign_over_SHA_1(string algorithm, bool expected)
    {
        using var rsa = TestKey.Rsa();
        var mock = new MockCertificate(_key, rsa) { Algorithm = algorithm };

        var verdict = Judge(mock, $"@cert-authority river {Line(rsa)}");

        Assert.Equal(expected ? HostKeyState.Certified : HostKeyState.Unexpected, verdict.State);
        Assert.Equal(expected ? null : SshCertificateProblem.UnknownAuthority, verdict.Problem);
    }

    [Theory]
    [InlineData("sk-ssh-ed25519@openssh.com")]
    [InlineData("ssh-mock")]
    public void An_authority_of_a_type_we_do_not_verify_is_not_known(string type)
    {
        var blob = Wired.Strings(Text(type), new byte[32], Text("ssh:"));
        var mock = Mock with { AuthorityKey = blob };

        var verdict = Judge(mock, $"@cert-authority river {type} {Convert.ToBase64String(blob)}");

        Assert.Equal(
            (HostKeyState.Unexpected, SshCertificateProblem.UnknownAuthority),
            (verdict.State, verdict.Problem!.Value)
        );
    }

    public static TheoryData<string> MadeBySshKeygen =>
        new(_files.Keys.Where(name => name.StartsWith("host-", StringComparison.Ordinal)));

    private static readonly Dictionary<string, byte[]> _files = File.ReadLines(
            KeyFiles.Data("certificates.txt")
        )
        .Select(line => line.Split(' '))
        .ToDictionary(parts => parts[0], parts => Convert.FromBase64String(parts[2]));

    [Theory]
    [MemberData(nameof(MadeBySshKeygen))]
    public void Certificates_of_ssh_keygen_are_judged_right(string name)
    {
        var certificate = Certificate.Parse(_files[name]);
        var authority =
            $"{certificate.AuthorityType} {Convert.ToBase64String(certificate.Authority.Span)}";

        var verdict = CertificateVerdict.At(
            "river",
            22,
            certificate,
            $"@cert-authority river {authority}"
        );

        SshCertificateProblem? expected = name switch
        {
            "host-sha1" or "host-short" => SshCertificateProblem.UnknownAuthority,
            "host-no-names" => SshCertificateProblem.OtherName,
            "host-expired" => SshCertificateProblem.OutsideValidity,
            "host-option" => SshCertificateProblem.UnsupportedCondition,
            _ => null,
        };
        Assert.Equal(expected, verdict.Problem);
        Assert.Equal(
            expected is null ? HostKeyState.Certified : HostKeyState.Unexpected,
            verdict.State
        );
        Assert.Equal($"mock {name}", certificate.Identifier);
    }

    [Theory]
    [InlineData("user-plain")]
    [InlineData("user-options")]
    public void User_certificates_of_ssh_keygen_are_read(string name)
    {
        var certificate = Certificate.Parse(_files[name]);

        certificate.RequireUser(DateTimeOffset.FromUnixTimeSeconds(_now));
        Assert.Equal(
            name == "user-plain" ? [] : ["force-command", "source-address"],
            certificate.CriticalOptions
        );
        Assert.Contains(
            "not for hosts",
            Assert.Throws<ProtocolException>(() => Check(certificate)).Message,
            StringComparison.Ordinal
        );
    }

    private string Authority(byte[]? key = null) =>
        "@cert-authority river " + PublicKey.Parse(key ?? _authority.Blob).Line;

    private static string Line(TestKey key) => PublicKey.Parse(key.Blob).Line;

    private static string Fingerprint(TestKey key) => PublicKey.FingerprintOf(key.Blob);

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    private static HostKeyVerdict Judge(MockCertificate mock, params string[] lines) =>
        JudgeAt("river", 22, mock, lines);

    private static HostKeyVerdict JudgeAt(
        string host,
        int port,
        MockCertificate mock,
        params string[] lines
    ) => CertificateVerdict.At(host, port, mock.Parse(), lines);

    private static CertificateCheck Check(Certificate certificate, KnownHostsName? name = null) =>
        new(
            certificate,
            name ?? new KnownHostsName("river", 22),
            DateTimeOffset.FromUnixTimeSeconds(_now)
        );
}
