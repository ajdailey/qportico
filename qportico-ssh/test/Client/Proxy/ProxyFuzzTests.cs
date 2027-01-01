using QPortico.Core.Security;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Proxy;

/// <summary>Random damage to the answers: only the two expected exceptions come out.</summary>
public sealed class ProxyFuzzTests
{
    private static readonly byte[][] _http =
    [
        "HTTP/1.1 200 OK\r\nVia: mock\r\n\r\nSSH-2.0-mock\r\n"u8.ToArray(),
        "HTTP/1.1 100 \r\n\r\nHTTP/1.0 200\n\n"u8.ToArray(),
        "HTTP/1.1 407 Login\r\nProxy-Authenticate: Digest a=\"b, \\\"c\", Basic d=e\r\n\r\n"u8.ToArray(),
        "HTTP/1.1 407 \r\nProxy-Authenticate: Digest realm=\"a\", nonce=\"b\", qop=\"auth\", algorithm=MD5-sess\r\n\r\n"u8.ToArray(),
        "HTTP/1.1 407 \r\nProxy-Authenticate: Digest realm=a,\r\n nonce=b,\r\n\tqop=auth\r\nX: y\r\n\r\n"u8.ToArray(),
        "HTTP/1.1 200 \r\nProxy-Authentication-Info: rspauth=\"00\", nc=00000001, qop=auth\r\n\r\n"u8.ToArray(),
    ];

    private static readonly byte[][] _socks5 =
    [
        Convert.FromHexString("050005000001C000020107E6"),
        Convert.FromHexString("050201000500000303616263FFFF"),
        Convert.FromHexString("05020100050000042001000000000000000000000000000107E6"),
    ];

    private static readonly byte[][] _socks4 = [Convert.FromHexString("005A07E6C0000201")];

    [Theory]
    [InlineData("http")]
    [InlineData("socks5")]
    [InlineData("socks4a")]
    public async Task A_damaged_answer_gives_only_the_expected_errors(string kind)
    {
        var samples = kind switch
        {
            "http" => _http,
            "socks5" => _socks5,
            _ => _socks4,
        };
        var mutator = new Mutator(Mutator.Seed, samples);
        var host = ProxyDestination.Of("mock.example", 22);
        using var password = new SecretText("mock");
        var offered = HttpChallenges.Read("Digest realm=a, nonce=b, qop=auth");
        var digest = new DigestLogin(DigestChallenge.BestOf(offered)!);
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var bytes = mutator.Next();
            using var talk = new Talk(bytes, closes: true);
            try
            {
                // Everything is there already, so nothing waits.
                var reply = await (
                    kind switch
                    {
                        "http" => HttpProxy.ConnectAsync(talk.Stream, host, "me", password, digest),
                        "socks5" => Socks5Proxy.ConnectAsync(talk.Stream, host, "me", password),
                        _ => Socks4Proxy.ConnectAsync(talk.Stream, host, "me"),
                    }
                );
                if (reply.Digest is { } challenge)
                {
                    // Whatever was read can be answered.
                    new DigestLogin(challenge).Answer("me", password, "CONNECT", "mock").Dispose();
                }
            }
            catch (Exception e) when (e is ProtocolException or EndOfStreamException)
            {
                // The expected ends.
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}");
            }
        }
    }
}
