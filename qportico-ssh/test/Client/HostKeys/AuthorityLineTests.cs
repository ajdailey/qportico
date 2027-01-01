using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>What a line about an authority says of a host it does not vouch for.</summary>
public sealed class AuthorityLineTests : IDisposable
{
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

    /// <summary>
    /// An authority for every host is no reason to warn about each new one, unless it signed the certificate and
    /// something in that is wrong.
    /// </summary>
    [Theory]
    [InlineData(SshCertificateProblem.UnknownAuthority, false)]
    [InlineData(SshCertificateProblem.OtherName, true)]
    [InlineData(SshCertificateProblem.OutsideValidity, true)]
    [InlineData(SshCertificateProblem.UnsupportedCondition, true)]
    public void An_authority_for_every_host_warns_about_what_it_signed(
        SshCertificateProblem problem,
        bool warns
    )
    {
        var line = $"@cert-authority * {Line(_authority)}";
        var mock = problem switch
        {
            SshCertificateProblem.UnknownAuthority => new MockCertificate(_key, _other),
            SshCertificateProblem.OtherName => Mock with { Principals = [Text("lake")] },
            SshCertificateProblem.OutsideValidity => Mock with { Before = 1_000 },
            _ => Mock with { Options = ["mock", ""] },
        };

        var verdict = Judge(mock, line);

        Assert.Equal(warns ? HostKeyState.Unexpected : HostKeyState.New, verdict.State);
        Assert.Equal(problem, verdict.Problem);
        Assert.Equal(problem, verdict.Warning.Certificate);
        Assert.Equal(HostKeyState.Certified, Judge(Mock, line).State);
    }

    /// <summary>It trusts nobody, but the host is no ordinary new one.</summary>
    [Theory]
    [InlineData("river", 2222, true)]
    [InlineData("riv*", 2222, true)]
    [InlineData("lake,river", 2222, true)]
    [InlineData("[river]:2200", 2222, true)]
    [InlineData("[river]:2222", 22, true)]
    [InlineData("[riv*]:2222", 22, true)]
    [InlineData("[*]:2222", 22, false)]
    [InlineData("riv*,!river", 2222, false)]
    [InlineData("[riv*]:2222,![river]:2222", 22, false)]
    [InlineData("[lake]:2222", 22, false)]
    [InlineData("lake", 2222, false)]
    public void An_authority_for_another_port_only_warns(string names, int port, bool warns)
    {
        var line = $"@cert-authority {names} {Line(_authority)}";
        foreach (var each in new[] { Mock, Mock with { Before = 1_000 } })
        {
            var verdict = CertificateVerdict.At("river", port, each.Parse(), line);

            Assert.Equal(warns ? HostKeyState.Unexpected : HostKeyState.New, verdict.State);
            Assert.Equal(
                warns ? SshCertificateProblem.OtherPort : null,
                verdict.Warning.Certificate
            );
        }
    }

    /// <summary>A hashed name shows only itself, so the name on port 22 is the only other one to find.</summary>
    [Fact]
    public void A_hashed_authority_for_the_name_without_the_port_warns_too()
    {
        var hashed = new KnownHostsName("river", 22).Write(hashed: true);

        var verdict = CertificateVerdict.At(
            "river",
            2222,
            Mock.Parse(),
            $"@cert-authority {hashed} {Line(_authority)}"
        );

        Assert.Equal(SshCertificateProblem.OtherPort, verdict.Warning.Certificate);
    }

    /// <summary>A damaged line for another port says nothing about this one.</summary>
    [Theory]
    [InlineData("[river]:2222", false)]
    [InlineData("river", true)]
    public void A_damaged_authority_counts_for_its_own_port_only(string names, bool counts)
    {
        var verdict = Judge(Mock, $"@cert-authority {names} ssh-ed25519 AAAA");

        Assert.Equal(counts ? HostKeyState.Unexpected : HostKeyState.New, verdict.State);
        Assert.Equal(counts, verdict.Warning.HasUnreadable);
    }

    [Fact]
    public void An_authority_for_this_port_counts_before_one_for_another()
    {
        string[] lines =
        [
            $"@cert-authority river {Line(_other)}",
            $"@cert-authority [river]:2222 {Line(_authority)}",
        ];

        Assert.Equal(
            HostKeyState.Certified,
            CertificateVerdict.At("river", 2222, Mock.Parse(), lines).State
        );
        Assert.Equal(
            SshCertificateProblem.OutsideValidity,
            CertificateVerdict
                .At("river", 2222, (Mock with { Before = 1_000 }).Parse(), lines)
                .Warning.Certificate
        );
    }

    /// <summary>The host's own key is named first, because it is revoked with any certificate.</summary>
    [Fact]
    public void The_verdict_tells_which_key_is_revoked()
    {
        var authority = $"@revoked * {Line(_authority)}";

        var verdict = Judge(Mock, $"@cert-authority river {Line(_authority)}", authority);

        Assert.Equal(
            PublicKey.FingerprintOf(_authority.Blob),
            verdict.RevokedAuthority?.Fingerprint
        );
        Assert.Equal("ecdsa-sha2-nistp256", verdict.RevokedAuthority?.Type);
        Assert.Null(Judge(Mock, authority, $"@revoked * {Line(_key)}").RevokedAuthority);
    }

    private static HostKeyVerdict Judge(MockCertificate mock, params string[] lines) =>
        CertificateVerdict.At("river", 22, mock.Parse(), lines);

    private static string Line(TestKey key) => PublicKey.Parse(key.Blob).Line;

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);
}
