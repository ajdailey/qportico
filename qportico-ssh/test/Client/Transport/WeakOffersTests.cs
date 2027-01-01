using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using Matching = QPortico.Ssh.Client.Transport.Negotiation;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>The weak names: when they are offered, what a failure says of them, and what is reported.</summary>
public sealed class WeakOffersTests
{
    private const string _etm = "hmac-sha2-256-etm@openssh.com";

    /// <summary>A strict host with one good algorithm for each use.</summary>
    private static readonly KeyExchangeInit _host = new()
    {
        Cookie = new byte[KeyExchangeInit.CookieLength],
        KeyExchanges = ["curve25519-sha256", "ext-info-s", "kex-strict-s-v00@openssh.com"],
        HostKeys = ["ssh-ed25519"],
        CiphersToHost = ["aes256-ctr"],
        CiphersToClient = ["aes256-ctr"],
        MacsToHost = ["hmac-sha2-256"],
        MacsToClient = ["hmac-sha2-256"],
        CompressionToHost = ["none"],
        CompressionToClient = ["none"],
    };

    /// <summary>The lists of the design, "Weak algorithms for one host".</summary>
    [Fact]
    public void The_weak_names_come_after_all_others()
    {
        var good = new Offers();
        var all = Offers.Create(allowWeak: true);

        Assert.Equal(
            [
                .. good.KeyExchanges,
                "diffie-hellman-group14-sha1",
                "diffie-hellman-group1-sha1",
                .. Offers.Markers,
            ],
            all.ToInit(new byte[16]).KeyExchanges
        );
        Assert.Equal([.. good.HostKeys, "ssh-rsa"], all.HostKeys);
        Assert.Equal([.. good.Ciphers, "aes256-cbc", "aes128-cbc", "3des-cbc"], all.Ciphers);
        Assert.Equal(all.Ciphers, all.CiphersToClient);
        Assert.Equal([.. good.Macs, "hmac-sha1"], all.Macs);
        Assert.Equal(all.Macs, all.MacsToClient);
        Assert.Equal((2_048, 1_024), (good.LeastRsaBits, all.LeastRsaBits));
    }

    /// <summary>A known RSA key moves its good algorithms only.</summary>
    [Fact]
    public void A_known_key_type_does_not_move_a_weak_name()
    {
        var offers = Offers.Create(allowWeak: true, knownTypes: "ssh-rsa");

        Assert.Equal(["rsa-sha2-512", "rsa-sha2-256", "ssh-ed25519"], offers.HostKeys.Take(3));
        Assert.Equal("ssh-rsa", offers.HostKeys[^1]);
    }

    [Fact]
    public void A_required_hybrid_and_weak_names_contradict_each_other() =>
        Assert.Throws<ArgumentException>(() =>
            Offers.Create(KeyExchangeProtection.HybridPostQuantum, allowWeak: true)
        );

    public static TheoryData<SshAlgorithmKind, bool, string> Names =>
        new()
        {
            { SshAlgorithmKind.KeyExchange, true, "diffie-hellman-group14-sha1" },
            { SshAlgorithmKind.KeyExchange, true, "diffie-hellman-group1-sha1" },
            { SshAlgorithmKind.HostKey, true, "ssh-rsa" },
            { SshAlgorithmKind.Cipher, true, "aes256-cbc" },
            { SshAlgorithmKind.Cipher, false, "aes128-cbc" },
            { SshAlgorithmKind.Cipher, true, "3des-cbc" },
            { SshAlgorithmKind.Mac, true, "hmac-sha1" },
            { SshAlgorithmKind.Mac, false, "hmac-sha1" },
        };

    [Theory]
    [MemberData(nameof(Names))]
    public void A_host_with_one_weak_name_only_needs_the_setting(
        SshAlgorithmKind kind,
        bool toHost,
        string name
    )
    {
        var host = With(_host, kind, toHost, ["mock", name]);

        var failure = Fails(new Offers(), host);

        Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
        Assert.Equal(kind, failure.Mismatch!.Kind);
        Assert.Equal(["mock", name], failure.Mismatch.Offered);
        Assert.True(failure.Mismatch.WeakWouldHelp);
        var chosen = Matching.Match(Offers.Create(allowWeak: true), host);
        Assert.Equal([new SshWeakness(kind, name)], Offers.FindWeak(chosen, Key()));
    }

    /// <summary>Every list has to have a match with the setting, not only the first that has none.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void The_setting_is_no_answer_when_another_list_has_no_match(
        SshAlgorithmKind kind,
        bool toHost,
        string name
    )
    {
        SshAlgorithmKind[] lists =
        [
            SshAlgorithmKind.KeyExchange,
            SshAlgorithmKind.HostKey,
            SshAlgorithmKind.Cipher,
            SshAlgorithmKind.Mac,
        ];
        foreach (var other in lists.Except([kind]))
        {
            var host = With(With(_host, kind, toHost, [name]), other, toHost, ["mock"]);
            Assert.False(Fails(new Offers(), host).Mismatch!.WeakWouldHelp, $"{other}");
            Assert.False(Fails(Offers.Create(allowWeak: true), host).Mismatch!.WeakWouldHelp);
        }
    }

    [Fact]
    public void Something_better_is_always_chosen()
    {
        var weak = Offers.Create(allowWeak: true);
        // Each weak name comes first in the host's list.
        var host = _host with
        {
            KeyExchanges = ["diffie-hellman-group1-sha1", .. _host.KeyExchanges],
            HostKeys = ["ssh-rsa", .. _host.HostKeys],
            CiphersToHost = ["3des-cbc", .. _host.CiphersToHost],
            CiphersToClient = ["aes256-cbc", .. _host.CiphersToClient],
            MacsToHost = ["hmac-sha1", .. _host.MacsToHost],
            MacsToClient = ["hmac-sha1", .. _host.MacsToClient],
        };

        var chosen = Matching.Match(weak, host);

        Assert.Equal(Matching.Match(new Offers(), host), chosen);
        Assert.Empty(Offers.FindWeak(chosen, Key()));
    }

    /// <summary>Hosts of the design's table that nothing helps.</summary>
    [Fact]
    public void Refused_always_is_refused_with_the_setting_too()
    {
        KeyExchangeInit[] hosts =
        [
            _host with
            {
                HostKeys = ["ssh-dss"],
            },
            _host with
            {
                KeyExchanges = ["diffie-hellman-group-exchange-sha1", "kex-strict-s"],
            },
            _host with
            {
                CiphersToHost = ["aes192-cbc", "arcfour", "none"],
            },
            _host with
            {
                MacsToClient = ["hmac-sha1-96", "hmac-md5", "hmac-sha1-etm@openssh.com", "none"],
            },
        ];
        foreach (var offers in new[] { new Offers(), Offers.Create(allowWeak: true) })
        {
            Assert.All(hosts, host => Assert.False(Fails(offers, host).Mismatch!.WeakWouldHelp));
        }
    }

    /// <summary>The host's own markers are no key exchanges, and a long list is cut.</summary>
    [Fact]
    public void A_mismatch_names_what_the_host_has()
    {
        var names = Enumerable.Range(100, 40).Select(number => $"mock{number}").ToArray();
        var host = _host with { KeyExchanges = [.. Offers.HostMarkers, .. names] };

        var mismatch = Fails(new Offers(), host).Mismatch!;

        Assert.Equal(names[..32], mismatch.Offered);
        mismatch = Fails(new Offers(), _host with { HostKeys = names }).Mismatch!;
        Assert.Equal(names[..32], mismatch.Offered);
        Assert.Null(Fails(new Offers(), _host with { CompressionToHost = ["zlib"] }).Mismatch);
    }

    [Fact]
    public void A_required_hybrid_is_never_answered_with_the_setting()
    {
        var offers = Offers.Create(KeyExchangeProtection.HybridPostQuantum);
        var hybrid = _host with { KeyExchanges = [offers.KeyExchanges[0], "kex-strict-s"] };

        var failure = Fails(offers, _host with { KeyExchanges = ["diffie-hellman-group1-sha1"] });
        Assert.Equal(SshFailure.ProtectionTooWeak, failure.Failure);
        Assert.Equal(SshAlgorithmKind.KeyExchange, failure.Mismatch!.Kind);
        Assert.False(failure.Mismatch.WeakWouldHelp);

        failure = Fails(offers, hybrid with { HostKeys = ["ssh-rsa"] });
        Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
        Assert.False(failure.Mismatch!.WeakWouldHelp);

        Assert.False(Matching.ShortKey(offers, 1_024).Mismatch!.WeakWouldHelp);
    }

    /// <summary>
    /// Someone in the middle can remove packets unseen from these pairs when the exchange is not strict
    /// (CVE-2023-48795): each direction counts, and only with this kind of MAC.
    /// </summary>
    [Theory]
    [InlineData("aes256-cbc", _etm, true)]
    [InlineData("3des-cbc", "hmac-sha2-512-etm@openssh.com", true)]
    [InlineData("aes256-cbc", "hmac-sha2-256", false)]
    [InlineData("3des-cbc", "hmac-sha1", false)]
    [InlineData("aes256-ctr", _etm, false)]
    public void Cbc_with_an_encrypted_mac_needs_a_strict_exchange(
        string cipher,
        string mac,
        bool needed
    )
    {
        var weak = Offers.Create(allowWeak: true);
        foreach (var toHost in new[] { true, false })
        {
            var strict = With(
                With(_host, SshAlgorithmKind.Cipher, toHost, [cipher]),
                SshAlgorithmKind.Mac,
                toHost,
                [mac]
            );
            Matching.Match(weak, strict);
            var host = strict with { KeyExchanges = ["curve25519-sha256"] };
            if (!needed)
            {
                Matching.Match(weak, host);
                continue;
            }
            var mismatch = Fails(weak, host).Mismatch!;
            Assert.Equal(SshAlgorithmKind.Cipher, mismatch.Kind);
            Assert.Equal([cipher], mismatch.Offered);
            // Without the setting the user is not sent to it, because it does not help.
            Assert.False(Fails(new Offers(), host).Mismatch!.WeakWouldHelp);
        }
    }

    /// <summary>The plain form is safe there, so a host that has both is not refused.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cbc_takes_the_plain_mac_of_a_host_that_is_not_strict(bool toHost)
    {
        const string plain = "hmac-sha2-256";
        var weak = Offers.Create(allowWeak: true);
        var strict = With(
            With(_host, SshAlgorithmKind.Cipher, toHost, ["aes256-cbc"]),
            SshAlgorithmKind.Mac,
            toHost,
            [_etm, plain]
        );

        Assert.Equal(plain, Mac(strict with { KeyExchanges = ["curve25519-sha256"] }));
        Assert.Equal(_etm, Mac(strict));

        string? Mac(KeyExchangeInit host)
        {
            var match = Matching.Match(weak, host);
            return toHost ? match.MacToHost : match.MacToClient;
        }
    }

    /// <summary>Each direction counts, and a name that both use is there once.</summary>
    [Fact]
    public void Every_weak_algorithm_in_use_is_reported()
    {
        var used = new Algorithms(
            "diffie-hellman-group1-sha1",
            "ssh-rsa",
            "3des-cbc",
            "aes256-cbc",
            "hmac-sha1",
            "hmac-sha1",
            Strict: false,
            SkipGuess: false
        );

        Assert.Equal(
            [
                new SshWeakness(SshAlgorithmKind.KeyExchange, "diffie-hellman-group1-sha1"),
                new SshWeakness(SshAlgorithmKind.HostKey, "ssh-rsa"),
                new SshWeakness(SshAlgorithmKind.Cipher, "3des-cbc"),
                new SshWeakness(SshAlgorithmKind.Cipher, "aes256-cbc"),
                new SshWeakness(SshAlgorithmKind.Mac, "hmac-sha1"),
                new SshWeakness(SshAlgorithmKind.HostKeySize, "2047"),
            ],
            Offers.FindWeak(used, Key(2_047))
        );
        var good = Matching.Match(new Offers(), _host);
        Assert.Empty(Offers.FindWeak(good, Key()));
        Assert.Equal(
            [new SshWeakness(SshAlgorithmKind.HostKeySize, "1024")],
            Offers.FindWeak(good, Key(1_024))
        );
        // A key of 256 bits of another type is not short.
        var curve = PublicKey.Parse(
            KeyBlobs.Ed25519(
                Vectors.Bytes("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a")
            )
        );
        Assert.Empty(Offers.FindWeak(good, curve));
    }

    /// <summary>What a later exchange offers was chosen by the first: no weak name joins it.</summary>
    [Fact]
    public void A_later_offer_adds_no_weak_name_and_names_no_setting()
    {
        foreach (var first in new[] { new Offers(), Offers.Create(allowWeak: true) })
        {
            var later = first.Keep(Matching.Match(first, _host));
            var init = later.ToInit(new byte[16]);

            Assert.Equal(["curve25519-sha256"], init.KeyExchanges);
            Assert.Equal(["ssh-ed25519"], init.HostKeys);
            Assert.Equal(
                ["aes256-ctr", "aes256-ctr"],
                [.. init.CiphersToHost, .. init.CiphersToClient]
            );
            Assert.Equal(
                ["hmac-sha2-256", "hmac-sha2-256"],
                [.. init.MacsToHost, .. init.MacsToClient]
            );
            var changed = Fails(later, _host with { CiphersToHost = ["3des-cbc"] });
            Assert.False(changed.Mismatch!.WeakWouldHelp);
        }
    }

    private static SshException Fails(Offers offers, KeyExchangeInit host) =>
        Assert.Throws<SshException>(() => Matching.Match(offers, host));

    private static PublicKey Key(int bits = 2_048) =>
        PublicKey.Parse(KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(bits)), bits);

    /// <summary>Changes one list of the host.</summary>
    private static KeyExchangeInit With(
        KeyExchangeInit host,
        SshAlgorithmKind kind,
        bool toHost,
        string[] names
    ) =>
        kind switch
        {
            SshAlgorithmKind.KeyExchange => host with { KeyExchanges = [.. names, "kex-strict-s"] },
            SshAlgorithmKind.HostKey => host with { HostKeys = names },
            SshAlgorithmKind.Cipher when toHost => host with { CiphersToHost = names },
            SshAlgorithmKind.Cipher => host with { CiphersToClient = names },
            SshAlgorithmKind.Mac when toHost => host with { MacsToHost = names },
            _ => host with { MacsToClient = names },
        };
}
