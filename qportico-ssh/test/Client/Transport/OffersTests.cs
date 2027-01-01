using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using Matching = QPortico.Ssh.Client.Transport.Negotiation;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>What we offer, and what is chosen from it.</summary>
public sealed class OffersTests
{
    private const string _chaCha = "chacha20-poly1305@openssh.com";

    /// <summary>A host with everything we have, in the other order.</summary>
    private static readonly KeyExchangeInit _host = Reverse(new Offers());

    [Fact]
    public void Our_order_decides()
    {
        var chosen = Matching.Match(new Offers(), _host);

        Assert.Equal("mlkem768x25519-sha256", chosen.KeyExchange);
        Assert.Equal("ssh-ed25519", chosen.HostKey);
        Assert.Equal("aes256-gcm@openssh.com", chosen.CipherToHost);
        Assert.Equal("aes256-gcm@openssh.com", chosen.CipherToClient);
        Assert.Null(chosen.MacToHost);
        Assert.Null(chosen.MacToClient);
        Assert.True(chosen.Strict);
        Assert.False(chosen.SkipGuess);
    }

    /// <summary>The lists of the design, "Algorithms offered". A change is a security decision.</summary>
    [Fact]
    public void The_offer_is_the_one_of_the_design()
    {
        var init = new Offers().ToInit(new byte[16]);

        Assert.Equal(
            "mlkem768x25519-sha256 sntrup761x25519-sha512 sntrup761x25519-sha512@openssh.com "
                + "curve25519-sha256 curve25519-sha256@libssh.org ecdh-sha2-nistp256 "
                + "ecdh-sha2-nistp384 ecdh-sha2-nistp521 diffie-hellman-group16-sha512 "
                + "diffie-hellman-group14-sha256 "
                + "ext-info-c kex-strict-c kex-strict-c-v00@openssh.com",
            string.Join(' ', init.KeyExchanges)
        );
        Assert.Equal(
            "ssh-ed25519 ecdsa-sha2-nistp256 ecdsa-sha2-nistp384 ecdsa-sha2-nistp521 "
                + "rsa-sha2-512 rsa-sha2-256",
            string.Join(' ', init.HostKeys)
        );
        Assert.Equal(
            "aes256-gcm@openssh.com aes128-gcm@openssh.com aes256-ctr aes128-ctr " + _chaCha,
            string.Join(' ', init.CiphersToHost)
        );
        Assert.Equal(
            "hmac-sha2-256-etm@openssh.com hmac-sha2-512-etm@openssh.com hmac-sha2-256 hmac-sha2-512",
            string.Join(' ', init.MacsToHost)
        );
        Assert.Equal(init.CiphersToHost, init.CiphersToClient);
        Assert.Equal(init.MacsToHost, init.MacsToClient);
        Assert.Equal(["none"], init.CompressionToHost);
        Assert.Equal(["none"], init.CompressionToClient);
        Assert.False(init.FirstPacketFollows);
    }

    [Fact]
    public void Every_name_offered_can_be_made()
    {
        var offers = new Offers().AddWeak();
        foreach (var name in offers.KeyExchanges)
        {
            KeyAgreement.Create(name).Dispose();
        }
        using var shared = new Secret([0, 0, 0, 1, 7]);
        using var agreement = KeyAgreement.Create("curve25519-sha256");
        var keys = agreement.DeriveKeys(shared, new byte[32], new byte[32]);
        foreach (var cipher in offers.Ciphers)
        {
            foreach (var mac in offers.Macs)
            {
                PacketCiphers.Create(cipher, mac, keys, toHost: true).Dispose();
            }
        }
    }

    [Fact]
    public void A_required_hybrid_offers_nothing_else()
    {
        var offers = Offers.Create(KeyExchangeProtection.HybridPostQuantum);

        Assert.Equal(3, offers.KeyExchanges.Count);
        Assert.All(offers.KeyExchanges, name =>
            Assert.Equal(
                KeyExchangeProtection.HybridPostQuantum,
                KeyExchangeAlgorithms.Classify(name)
            )
        );
        Fails(
            offers,
            _host with
            {
                KeyExchanges = ["curve25519-sha256", "kex-strict-s"],
            },
            SshFailure.ProtectionTooWeak
        );
    }

    /// <summary>So a host that still has a known key shows it.</summary>
    [Fact]
    public void Known_key_types_come_first()
    {
        Assert.Equal(
            [
                "ecdsa-sha2-nistp521",
                "rsa-sha2-512",
                "rsa-sha2-256",
                "ssh-ed25519",
                "ecdsa-sha2-nistp256",
                "ecdsa-sha2-nistp384",
            ],
            Offers.Create(knownTypes: ["ssh-rsa", "ecdsa-sha2-nistp521", "other"]).HostKeys
        );
        Assert.Equal(new Offers().HostKeys, Offers.Create().HostKeys);
    }

    /// <summary>
    /// A later exchange can only give what the user saw at first: each direction its own names, and no
    /// marker, because only the first <c>KEXINIT</c> decides on the strict form.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_later_offer_has_only_what_was_chosen(bool strict)
    {
        var chosen = new Algorithms(
            "ecdh-sha2-nistp256",
            "rsa-sha2-256",
            "aes128-ctr",
            "aes256-gcm@openssh.com",
            "hmac-sha2-512",
            null,
            strict,
            SkipGuess: false
        );

        var later = new Offers().Keep(chosen);
        var init = later.ToInit(new byte[16]);

        Assert.Equal(["ecdh-sha2-nistp256"], init.KeyExchanges);
        Assert.Equal(["rsa-sha2-256"], init.HostKeys);
        Assert.Equal(["aes128-ctr"], init.CiphersToHost);
        Assert.Equal(["aes256-gcm@openssh.com"], init.CiphersToClient);
        Assert.Equal(["hmac-sha2-512"], init.MacsToHost);
        // Not used, and an empty list could confuse a host.
        Assert.Equal(new Offers().Macs, init.MacsToClient);
        Assert.Equal(chosen, Matching.Match(later, _host));
        Assert.Equal(
            chosen,
            Matching.Match(later, _host with { KeyExchanges = ["ecdh-sha2-nistp256"] })
        );
    }

    [Fact]
    public void Nothing_in_common_fails_with_what_the_host_has()
    {
        string[] mock = ["mock-one", "mock-two"];
        KeyExchangeInit[] hosts =
        [
            _host with
            {
                KeyExchanges = mock,
            },
            _host with
            {
                HostKeys = mock,
            },
            _host with
            {
                CiphersToHost = mock,
            },
            _host with
            {
                CiphersToClient = mock,
            },
            _host with
            {
                CiphersToHost = ["aes256-ctr"],
                MacsToHost = mock,
            },
            _host with
            {
                CiphersToClient = ["aes256-ctr"],
                MacsToClient = mock,
            },
            _host with
            {
                CompressionToHost = mock,
            },
            _host with
            {
                CompressionToClient = mock,
            },
        ];
        foreach (var host in hosts)
        {
            var failure = Fails(new Offers(), host, SshFailure.NoCommonAlgorithm);
            Assert.EndsWith("mock-one, mock-two", failure.Message);
        }
        KeyExchangeInit[] empty =
        [
            _host with
            {
                KeyExchanges = [],
            },
            _host with
            {
                HostKeys = [],
            },
            _host with
            {
                CiphersToHost = [],
            },
        ];
        Assert.All(empty, host => Fails(new Offers(), host, SshFailure.NoCommonAlgorithm));

        var many = Enumerable.Range(100, 200).Select(number => $"mock{number}").ToArray();
        var cut = Fails(
            new Offers(),
            _host with
            {
                KeyExchanges = many,
            },
            SshFailure.NoCommonAlgorithm
        );
        Assert.EndsWith("mock131", cut.Message);
    }

    /// <summary>A MAC counts only where the cipher has no tag of its own.</summary>
    [Fact]
    public void Each_direction_has_its_own_choice()
    {
        var chosen = Matching.Match(
            new Offers(),
            _host with
            {
                CiphersToHost = ["aes128-ctr"],
                MacsToHost = ["hmac-sha2-512"],
                CiphersToClient = ["aes128-gcm@openssh.com"],
                MacsToClient = ["mock"],
            }
        );

        Assert.Equal("aes128-ctr", chosen.CipherToHost);
        Assert.Equal("hmac-sha2-512", chosen.MacToHost);
        Assert.Equal("aes128-gcm@openssh.com", chosen.CipherToClient);
        Assert.Null(chosen.MacToClient);
    }

    /// <summary>A marker that the host repeats is no key exchange.</summary>
    [Fact]
    public void Markers_are_never_chosen() =>
        Fails(
            new Offers(),
            _host with
            {
                KeyExchanges = [.. Offers.Markers, "ext-info-s", "kex-strict-s"],
            },
            SshFailure.NoCommonAlgorithm
        );

    [Theory]
    [InlineData("kex-strict-s", true)]
    [InlineData("kex-strict-s-v00@openssh.com", true)]
    [InlineData("kex-strict-c", false)]
    [InlineData("kex-strict-c-v00@openssh.com", false)]
    [InlineData("kex-strict-s-v01@openssh.com", false)]
    [InlineData("ext-info-s", false)]
    public void Only_the_hosts_markers_make_the_exchange_strict(string marker, bool strict)
    {
        var host = _host with { KeyExchanges = ["curve25519-sha256", marker] };

        Assert.Equal(strict, Matching.Match(new Offers(), host).Strict);
        foreach (
            var weak in new[]
            {
                host with
                {
                    CiphersToHost = [_chaCha],
                },
                host with
                {
                    CiphersToClient = [_chaCha],
                },
            }
        )
        {
            if (strict)
            {
                Matching.Match(new Offers(), weak);
            }
            else
            {
                Fails(new Offers(), weak, SshFailure.NoCommonAlgorithm);
            }
        }
    }

    [Theory]
    [InlineData("mlkem768x25519-sha256", "ssh-ed25519", false)]
    [InlineData("curve25519-sha256", "ssh-ed25519", true)]
    [InlineData("mlkem768x25519-sha256", "rsa-sha2-512", true)]
    [InlineData("mock", "ssh-ed25519", true)]
    public void A_guess_is_wrong_when_either_first_name_differs(
        string keyExchange,
        string hostKey,
        bool wrong
    )
    {
        var host = _host with
        {
            KeyExchanges = [keyExchange, .. _host.KeyExchanges],
            HostKeys = [hostKey, .. _host.HostKeys],
        };

        Assert.False(Matching.Match(new Offers(), host).SkipGuess);
        host = host with { FirstPacketFollows = true };
        Assert.Equal(wrong, Matching.Match(new Offers(), host).SkipGuess);
    }

    private static SshException Fails(Offers offers, KeyExchangeInit host, SshFailure failure)
    {
        var thrown = Assert.Throws<SshException>(() => Matching.Match(offers, host));
        Assert.Equal(failure, thrown.Failure);
        return thrown;
    }

    private static KeyExchangeInit Reverse(Offers offers) =>
        offers.ToInit(new byte[16]) with
        {
            KeyExchanges = [.. offers.KeyExchanges.Reverse(), "ext-info-s", "kex-strict-s"],
            HostKeys = [.. offers.HostKeys.Reverse()],
            CiphersToHost = [.. offers.Ciphers.Reverse()],
            CiphersToClient = [.. offers.Ciphers.Reverse()],
        };
}
