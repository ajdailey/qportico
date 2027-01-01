using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>Certificates damaged at random, through the parser, the check and the text for the log.</summary>
public sealed class CertificateFuzzTests : IDisposable
{
    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _authority = TestKey.Ecdsa();
    private readonly TestKey _rsa = TestKey.Rsa();

    public void Dispose()
    {
        _key.Dispose();
        _authority.Dispose();
        _rsa.Dispose();
    }

    /// <summary>A tenth of the cases: each one that is whole costs a signature.</summary>
    [Fact]
    public void Only_whole_certificates_are_valid_and_others_have_one_kind_of_failure()
    {
        byte[][] samples =
        [
            new MockCertificate(_key, _authority).Build(),
            new MockCertificate(_rsa, _authority)
            {
                Options = ["a", "1", "b", "2"],
                Extensions = ["c", "", "d", "x"],
            }.Build(),
            new MockCertificate(_key, _rsa)
            {
                Algorithm = "rsa-sha2-512",
                Principals = [Text("lake"), Text("r*")],
            }.Build(),
            new MockCertificate(_key, _authority) { Role = 1 }.Build(),
        ];
        var mutator = new Mutator(Mutator.Seed, samples);
        var name = new KnownHostsName("river", 22);
        KnownHostsLine[] lines =
        [
            .. new[] { _authority, _rsa }.Select(key =>
                KnownLine.Read(
                    Text($"@cert-authority river {PublicKey.Parse(key.Blob).Line}"),
                    name
                )!
            ),
        ];
        for (var i = 0; i < Mutator.Cases / 10; i++)
        {
            var bytes = mutator.Next();
            try
            {
                var certificate = Certificate.Parse(bytes);
                Assert.DoesNotContain(certificate.ToString(), char.IsControl);
                Assert.DoesNotContain(certificate.ShownPrincipals, char.IsControl);
                var check = new CertificateCheck(certificate, name, DateTimeOffset.UnixEpoch);
                if (check.FindProblem(lines) is null)
                {
                    Assert.Contains(samples, sample => sample.AsSpan().SequenceEqual(bytes));
                }
            }
            catch (ProtocolException)
            {
                // The only exception for what a host can send.
            }
            catch (Exception e)
            {
                Assert.Fail($"Seed {Mutator.Seed}, case {i}: {e}");
            }
        }
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);
}
