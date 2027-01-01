using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The decision about a host certificate with a real file: the offer, the question and the log.</summary>
public sealed class CertificateDecisionTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();
    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _authority = TestKey.Ecdsa();
    private readonly ManualTime _time = new()
    {
        Start = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000),
    };

    private string FilePath => _folder.File("known_hosts");

    private MockCertificate Mock => new(_key, _authority);

    public void Dispose()
    {
        _key.Dispose();
        _authority.Dispose();
        _folder.Dispose();
    }

    [Theory]
    [InlineData("@cert-authority river KEY", true)]
    [InlineData("@cert-authority * KEY", true)]
    [InlineData("@cert-authority lake KEY", false)]
    [InlineData("@cert-authority [river]:2222 KEY", false)]
    [InlineData("@cert-authority river damaged", false)]
    [InlineData("river KEY", false)]
    [InlineData("@revoked river KEY", false)]
    public async Task Certificates_are_offered_only_with_a_known_authority(
        string line,
        bool expected
    )
    {
        WriteAuthority(line);

        var offers = await Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded();

        Assert.Equal(expected, offers.HostKeys.Any(Certificate.IsName));
    }

    [Fact]
    public async Task A_valid_certificate_asks_and_writes_nothing()
    {
        WriteAuthority();
        var before = File.ReadAllText(FilePath);
        var questions = new Questions();
        var decision = Decision(questions);
        var end = DateTimeOffset.FromUnixTimeSeconds(1_800_000_100);

        await DecideAsync(decision, Mock with { Before = (ulong)end.ToUnixTimeSeconds() });

        Assert.Empty(questions.Asked);
        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.Equal(
            new SshHostCertificate(
                "mock id",
                "ecdsa-sha2-nistp256",
                PublicKey.FingerprintOf(_authority.Blob),
                end
            ),
            decision.Certificate
        );
        Assert.Contains(_log.Lines, line => line.Contains("vouches", StringComparison.Ordinal));
        Assert.Empty(_log.Warnings);
    }

    /// <summary>
    /// An authority for every host need not have signed for this one. A foreign certificate would hide the known
    /// key and raise a false alarm.
    /// </summary>
    [Fact]
    public async Task A_known_key_goes_before_the_certificates_of_an_authority_for_every_host()
    {
        var known = $"river {MockKeys.P384.Line}";
        WriteAuthority($"@cert-authority * KEY\n{known}");

        var offers = await Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded();

        Assert.Equal(
            ["ecdsa-sha2-nistp384", "ecdsa-sha2-nistp384-cert-v01@openssh.com"],
            offers.HostKeys.Take(2)
        );
        Assert.Equal(offers.HostKeys.Count, offers.HostKeys.Distinct().Count());
        Assert.Equal(12, offers.HostKeys.Count);
    }

    /// <summary>Nobody wants the host to show a key that is refused then.</summary>
    [Fact]
    public async Task A_revoked_key_does_not_count_as_known_in_the_offer()
    {
        var old = MockKeys.P384.Line;
        WriteAuthority($"@cert-authority * KEY\nriver {old}\n@revoked * {old}");

        var offers = await Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded();

        Assert.All(offers.HostKeys.Take(6), name => Assert.True(Certificate.IsName(name)));
        Assert.Equal("ssh-ed25519", offers.HostKeys[6]);
    }

    /// <summary>Once an attempt, for the first line; the log has every one.</summary>
    [Theory]
    [InlineData("@revoked *", false)]
    [InlineData("@ revoked *", true)]
    [InlineData("@mock lake", true)]
    public async Task A_line_without_effect_that_can_revoke_is_reported(
        string start,
        bool hasUnknownMarker
    )
    {
        var line = $"{start} {MockKeys.Any("ssh-mock", [1])}";
        WriteAuthority($"@cert-authority river KEY\n{line}\n{line}");
        var questions = new Questions();

        await DecideAsync(Decision(questions), Mock);

        Assert.Equal([(FilePath, 2, hasUnknownMarker)], questions.Ignored);
        Assert.Equal(2, _log.Warnings.Count);
    }

    /// <summary>Whoever has the known key cannot lead the client around an authority for the host itself.</summary>
    [Theory]
    [InlineData("@cert-authority river KEY")]
    [InlineData("@cert-authority * KEY\n@cert-authority river KEY")]
    [InlineData("@cert-authority river KEY\n@cert-authority * KEY")]
    [InlineData("@cert-authority r* KEY")]
    public async Task An_authority_for_the_host_goes_before_its_known_keys(string authorities)
    {
        WriteAuthority($"river {MockKeys.P384.Line}\n{authorities}");

        var offers = await Decision(new Questions()).OfferAsync(CancellationToken.None).Bounded();

        Assert.All(offers.HostKeys.Take(6), name => Assert.True(Certificate.IsName(name)));
        Assert.DoesNotContain(offers.HostKeys.Skip(6), Certificate.IsName);
    }

    [Fact]
    public async Task Without_a_vouching_certificate_the_plain_question_says_so()
    {
        using var foreign = TestKey.Ecdsa();
        WriteAuthority("@cert-authority * KEY");
        var questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.Once) };

        await DecideAsync(Decision(questions), new MockCertificate(_key, foreign));

        Assert.StartsWith(
            "trust despite an authority",
            Assert.Single(questions.Asked),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task A_revoked_authority_is_named_in_the_failure_and_the_log()
    {
        WriteAuthority("@cert-authority river KEY\n@revoked * KEY");

        var e = await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(Decision(new Questions()), Mock)
        );

        var authority = PublicKey.FingerprintOf(_authority.Blob);
        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
        Assert.Equal(authority, e.RevokedAuthority?.Fingerprint);
        Assert.Equal(authority, e.Copy().RevokedAuthority?.Fingerprint);
        Assert.Equal(PublicKey.FingerprintOf(_key.Blob), e.HostKey?.Fingerprint);
        Assert.Contains(authority, e.Message, StringComparison.Ordinal);
        Assert.Contains(authority, Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    /// <summary>What we state comes first, and the text of the certificate cannot end its quotation.</summary>
    [Fact]
    public async Task The_text_of_a_certificate_cannot_pass_for_ours()
    {
        using var foreign = TestKey.Ecdsa();
        WriteAuthority();
        const string forged = "x\"; its authority is known for this host. \\\"";
        var mock = new MockCertificate(_key, foreign)
        {
            Id = System.Text.Encoding.UTF8.GetBytes(forged),
        };

        await Assert.ThrowsAsync<SshException>(() => DecideAsync(Decision(new Questions()), mock));

        var line = Assert.Single(_log.Warnings);
        Assert.StartsWith(
            "The certificate of river does not count: its authority is not known for this host",
            line,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "name \"x\\\"; its authority is known for this host. \\\\\\\"\"",
            line,
            StringComparison.Ordinal
        );
    }

    /// <summary>The user trusts the plain key, and the certificate is not said to have helped.</summary>
    [Fact]
    public async Task An_expired_certificate_raises_the_strong_question()
    {
        WriteAuthority();
        SshHostKeyWarning? warning = null;
        var questions = new Questions
        {
            TrustOther = shown =>
            {
                warning = shown;
                return SshTrust.Always;
            },
        };
        var decision = Decision(questions);
        var mock = Mock with { Before = 1_800_000_000, Id = "a\nforged line"u8.ToArray() };

        await DecideAsync(decision, mock);

        Assert.Equal(SshCertificateProblem.OutsideValidity, warning!.Certificate);
        Assert.Equal(PublicKey.FingerprintOf(_key.Blob), warning.Shown.Fingerprint);
        Assert.Null(decision.Certificate);
        Assert.EndsWith(
            $"river {PublicKey.Parse(_key.Blob).Line}\n",
            File.ReadAllText(FilePath),
            StringComparison.Ordinal
        );
        var line = Assert.Single(_log.Warnings);
        Assert.Contains("it is not valid now", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
    }

    [Theory]
    [InlineData(SshCertificateProblem.UnknownAuthority, "its authority is not known")]
    [InlineData(SshCertificateProblem.OtherName, "it is for \"lake\";")]
    [InlineData(SshCertificateProblem.UnsupportedCondition, "it requires \"mock\";")]
    public async Task The_log_names_the_reason(SshCertificateProblem problem, string reason)
    {
        using var other = TestKey.Ecdsa();
        WriteAuthority();
        var mock = problem switch
        {
            SshCertificateProblem.UnknownAuthority => new MockCertificate(_key, other),
            SshCertificateProblem.OtherName => Mock with { Principals = ["lake"u8.ToArray()] },
            _ => Mock with { Options = ["mock", ""] },
        };

        var e = await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(Decision(new Questions()), mock)
        );

        Assert.Equal(SshFailure.HostNotTrusted, e.Failure);
        Assert.Contains(reason, Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_log_says_that_a_certificate_names_no_host()
    {
        WriteAuthority();

        await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(Decision(new Questions()), Mock with { Principals = [] })
        );

        Assert.Contains(
            "it names no host;",
            Assert.Single(_log.Warnings),
            StringComparison.Ordinal
        );
    }

    /// <summary>The session must not show a certificate that did not count.</summary>
    [Fact]
    public async Task A_known_key_with_an_expired_certificate_names_none()
    {
        File.WriteAllText(FilePath, $"river {PublicKey.Parse(_key.Blob).Line}\n");
        var questions = new Questions();
        var decision = Decision(questions);

        await DecideAsync(decision, Mock with { Before = 1_000 });

        Assert.Empty(questions.Asked);
        Assert.Null(decision.Certificate);
    }

    [Fact]
    public async Task A_forged_certificate_raises_no_question()
    {
        using var other = TestKey.Ecdsa();
        WriteAuthority();
        var questions = new Questions();

        await Assert.ThrowsAsync<ProtocolException>(() =>
            DecideAsync(
                Decision(questions),
                new MockCertificate(_key, other) { AuthorityKey = _authority.Blob }
            )
        );

        Assert.Empty(questions.Asked);
    }

    private void WriteAuthority(string line = "@cert-authority river KEY") =>
        File.WriteAllText(
            FilePath,
            line.Replace("KEY", PublicKey.Parse(_authority.Blob).Line, StringComparison.Ordinal)
                + "\n"
        );

    private HostKeyDecision Decision(Questions questions) =>
        new(
            new SshTarget("river", "someone") { KnownHosts = [FilePath] },
            questions,
            _log,
            OsTraits.Current,
            _time
        );

    private static Task DecideAsync(HostKeyDecision decision, MockCertificate mock)
    {
        var certificate = mock.Parse();
        return decision
            .DecideAsync(new(certificate.Key!, certificate), CancellationToken.None)
            .Bounded();
    }
}
