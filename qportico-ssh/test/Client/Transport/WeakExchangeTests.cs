using System.Security.Cryptography;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>Weak algorithms against a host the test plays, with and without the setting.</summary>
public sealed class WeakExchangeTests
{
    private const string _sha1Key = "ssh-rsa";

    private static readonly string[] _weakNames =
    [
        "diffie-hellman-group14-sha1",
        "diffie-hellman-group1-sha1",
        _sha1Key,
        "aes256-cbc",
        "aes128-cbc",
        "3des-cbc",
        "hmac-sha1",
    ];

    /// <summary>
    /// A host that has nothing better: key exchange, bits of its key, its algorithm, the ciphers to it
    /// and from it, the MACs likewise, and whether it is strict.
    /// </summary>
    public static TheoryData<string, int, string, string, string, string, string, bool> Hosts =>
        new()
        {
            // The oldest devices.
            {
                "diffie-hellman-group1-sha1",
                1_024,
                _sha1Key,
                "3des-cbc",
                "3des-cbc",
                "hmac-sha1",
                "hmac-sha1",
                false
            },
            {
                "diffie-hellman-group14-sha1",
                2_048,
                _sha1Key,
                "aes256-cbc",
                "aes128-cbc",
                "hmac-sha1",
                "hmac-sha2-256",
                false
            },
            {
                "curve25519-sha256",
                1_088,
                "rsa-sha2-512",
                "aes128-cbc",
                "aes256-ctr",
                "hmac-sha2-512-etm@openssh.com",
                "hmac-sha1",
                true
            },
            {
                "ecdh-sha2-nistp256",
                1_984,
                "rsa-sha2-256",
                "aes256-ctr",
                "3des-cbc",
                "hmac-sha2-256",
                "hmac-sha2-256-etm@openssh.com",
                true
            },
        };

    [Theory]
    [MemberData(nameof(Hosts))]
    public async Task With_the_setting_each_weak_algorithm_works_and_is_reported(
        string keyExchange,
        int bits,
        string hostKey,
        string toHost,
        string toClient,
        string macToHost,
        string macToClient,
        bool strict
    )
    {
        using var rsa = RSA.Create(bits);
        using var host = new ScriptedHost
        {
            KeyExchange = keyExchange,
            Rsa = rsa,
            RsaAlgorithm = hostKey,
            Strict = strict,
        };
        host.Init = host.Init with
        {
            KeyExchanges = strict ? [keyExchange, "kex-strict-s"] : [keyExchange],
            HostKeys = [hostKey],
            CiphersToHost = [toHost],
            CiphersToClient = [toClient],
            MacsToHost = [macToHost],
            MacsToClient = [macToClient],
        };
        await using var attempt = new Attempt(host.Near, Offers.Create(allowWeak: true));
        var playing = host.PlayAsync();

        var result = await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();

        string?[] used = [keyExchange, hostKey, toHost, toClient, macToHost, macToClient];
        var expected = used.Intersect(_weakNames).ToList();
        if (bits < 2_048)
        {
            expected.Add($"{bits}");
        }
        Assert.Equal(expected, result.Weak.Select(weakness => weakness.Name));
        Assert.Equal(expected.Count, attempt.Log.Warnings.Count);
        Assert.All(expected, name =>
            Assert.Contains(attempt.Log.Warnings, line => line.Split(' ')[^1] == name)
        );

        // New keys with the same algorithms, and data both ways.
        attempt.Link.LoggedIn();
        var reading = attempt.Link.ReadAsync(CancellationToken.None).AsTask();
        await host.RenewAsync();
        AssertOffersOnly(host.ClientInit, used!);
        await host.SendAsync(OpenLink.Data(5, 3_000));
        Assert.Equal(5, OpenLink.Number(await reading.Bounded()));
        await SendAsync(attempt.Link, 6).Bounded();
        Assert.Equal(6, OpenLink.Number(await host.ReadAsync(MessageType.ChannelData)));
    }

    /// <summary>With the setting, a host that has something better uses it.</summary>
    [Fact]
    public async Task A_host_with_something_better_gets_nothing_weak()
    {
        using var host = new ScriptedHost();
        host.Init = host.Init with
        {
            KeyExchanges = [.. host.Init.KeyExchanges, "diffie-hellman-group1-sha1"],
            HostKeys = [.. host.Init.HostKeys, _sha1Key],
            CiphersToHost = [.. host.Init.CiphersToHost, "3des-cbc"],
            CiphersToClient = [.. host.Init.CiphersToClient, "3des-cbc"],
            MacsToHost = [.. host.Init.MacsToHost, "hmac-sha1"],
            MacsToClient = [.. host.Init.MacsToClient, "hmac-sha1"],
        };
        await using var attempt = new Attempt(host.Near, Offers.Create(allowWeak: true));
        var playing = host.PlayAsync();

        var result = await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();

        Assert.Empty(result.Weak);
        Assert.Empty(attempt.Log.Warnings);
    }

    /// <summary>No name goes out, in the first exchange or in a later one of either side.</summary>
    [Fact]
    public async Task Without_the_setting_no_weak_name_is_sent()
    {
        await using var open = await OpenLink.CreateAsync();
        AssertNotWeak(open.Host.ClientInit);

        var reading = open.ReadAsync();
        await open.Host.RenewAsync();

        AssertNotWeak(open.Host.ClientInit);
        await open.Host.SendAsync(OpenLink.Data(1));
        await reading.Bounded();

        static void AssertNotWeak(KeyExchangeInit init) =>
            Assert.Empty(Names(init).Intersect(_weakNames));
    }

    /// <summary>
    /// The host has good algorithms too, which are agreed on, and then uses a weak one all the same.
    /// </summary>
    [Theory]
    [InlineData("key exchange", false)]
    [InlineData("signature", false)]
    [InlineData("signature name", false)]
    [InlineData("cipher", false)]
    [InlineData("MAC", false)]
    [InlineData("key exchange", true)]
    [InlineData("signature", true)]
    [InlineData("signature name", true)]
    [InlineData("cipher", true)]
    [InlineData("MAC", true)]
    public async Task A_weak_algorithm_that_was_not_agreed_on_ends_the_attempt(
        string use,
        bool allowed
    )
    {
        using var rsa = RSA.Create(2_048);
        var asked = 0;
        var agrees = use is "cipher" or "MAC";
        using var host = new ScriptedHost
        {
            KeyExchange =
                use == "key exchange"
                    ? "diffie-hellman-group14-sha1"
                    : "diffie-hellman-group14-sha256",
            Rsa = rsa,
            RsaAlgorithm = use == "signature" ? _sha1Key : "rsa-sha2-256",
            ChangeSignature = signature =>
                use == "signature name"
                    ? KeyBlobs.Signature(_sha1Key, signature[^256..])
                    : signature,
        };
        host.Init = host.Init with
        {
            KeyExchanges =
            [
                "diffie-hellman-group14-sha1",
                "diffie-hellman-group14-sha256",
                "kex-strict-s",
            ],
            HostKeys = [_sha1Key, "rsa-sha2-256"],
            CiphersToClient = ["3des-cbc", "aes256-ctr"],
            MacsToClient = ["hmac-sha1", "hmac-sha2-256"],
        };
        await using var attempt = new Attempt(
            host.Near,
            allowed ? Offers.Create(allowWeak: true) : null
        )
        {
            Decide = (_, _) =>
            {
                asked++;
                return Task.CompletedTask;
            },
        };
        var playing = ScriptedHost.EndedAsync(PlayAsync());

        await Assert.ThrowsAsync<ProtocolException>(async () =>
        {
            await attempt.ExchangeAsync().Beside(playing);
            await attempt.RequestServiceAsync().Beside(playing);
        });

        await attempt.DisposeAsync();
        await playing;
        Assert.Equal(agrees ? 1 : 0, asked);

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            if (!agrees)
            {
                await host.ExpectEndAsync();
                return;
            }
            // From here it uses the first name of its list, whatever the client chose.
            host.Init = use switch
            {
                "cipher" => host.Init with { MacsToClient = ["hmac-sha2-256"] },
                _ => host.Init with { CiphersToClient = ["aes256-ctr"] },
            };
            await host.NewKeysAsync();
            await host.AcceptAsync();
            // With a plain MAC the client reads on up to the largest packet before it fails.
            await host.SendRawAsync(new byte[WireLimits.Packet + 64]);
        }
    }

    /// <summary>
    /// The size shows only in the reply. The attempt ends before any question and before the signature
    /// counts; from 1024 bits on the setting helps.
    /// </summary>
    [Theory]
    [InlineData(2_047, false, true)]
    [InlineData(1_024, false, true)]
    [InlineData(1_023, false, false)]
    [InlineData(1_023, true, false)]
    [InlineData(512, true, false)]
    public async Task A_short_host_key_ends_the_attempt_with_its_size(
        int bits,
        bool allowed,
        bool helps
    )
    {
        using var rsa = RSA.Create(2_048);
        using var host = new ScriptedHost
        {
            Rsa = rsa,
            ShownKey = KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(bits)),
        };
        host.Init = host.Init with { HostKeys = ["rsa-sha2-256"] };

        var (failure, sent) = await RefusedAsync(host, allowed);

        Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
        Assert.Equal(SshAlgorithmKind.HostKeySize, failure.Mismatch!.Kind);
        Assert.Equal([$"{bits}"], failure.Mismatch.Offered);
        Assert.Equal(helps, failure.Mismatch.WeakWouldHelp);
        Assert.Empty(sent);
    }

    /// <summary>Hosts without a match: nothing follows our <c>KEXINIT</c>, and nobody is asked.</summary>
    [Theory]
    [InlineData("ssh-rsa", "aes256-ctr", "hmac-sha2-256", false, SshAlgorithmKind.HostKey, true)]
    [InlineData("ssh-dss", "aes256-ctr", "hmac-sha2-256", false, SshAlgorithmKind.HostKey, false)]
    [InlineData("ssh-dss", "aes256-ctr", "hmac-sha2-256", true, SshAlgorithmKind.HostKey, false)]
    [InlineData("ssh-rsa", "3des-cbc", "hmac-sha1", false, SshAlgorithmKind.HostKey, true)]
    [InlineData(
        "ssh-rsa",
        "aes256-cbc",
        "hmac-sha2-256-etm@openssh.com",
        true,
        SshAlgorithmKind.Cipher,
        false
    )]
    public async Task A_host_without_a_match_ends_the_attempt(
        string hostKey,
        string cipher,
        string mac,
        bool allowed,
        SshAlgorithmKind kind,
        bool helps
    )
    {
        using var host = new ScriptedHost { Strict = false };
        host.Init = host.Init with
        {
            KeyExchanges = [host.KeyExchange],
            HostKeys = [hostKey],
            CiphersToHost = [cipher],
            CiphersToClient = [cipher],
            MacsToHost = [mac],
            MacsToClient = [mac],
        };

        var (failure, sent) = await RefusedAsync(host, allowed);

        Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
        Assert.Equal((kind, helps), (failure.Mismatch!.Kind, failure.Mismatch.WeakWouldHelp));
        Assert.Empty(sent);
    }

    /// <summary>The first exchange was good, and the host has only weak names in the next.</summary>
    [Theory]
    [InlineData("key exchange")]
    [InlineData("host key")]
    [InlineData("cipher")]
    [InlineData("MAC")]
    public async Task A_later_exchange_cannot_change_to_a_weak_algorithm(string use)
    {
        using var host = new ScriptedHost();
        await using var attempt = new Attempt(host.Near, Offers.Create(allowWeak: true));
        var playing = host.PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();
        attempt.Link.LoggedIn();
        host.Init = use switch
        {
            "key exchange" => host.Init with { KeyExchanges = ["diffie-hellman-group14-sha1"] },
            "host key" => host.Init with { HostKeys = [_sha1Key] },
            "cipher" => host.Init with { CiphersToHost = ["aes256-cbc"] },
            _ => host.Init with { MacsToClient = ["hmac-sha1"] },
        };
        var reading = attempt.Link.ReadAsync(CancellationToken.None).AsTask();

        await host.SendInitAsync();

        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        await host.ReadInitAsync();
        AssertOffersOnly(
            host.ClientInit,
            [host.KeyExchange, "ecdsa-sha2-nistp256", "aes256-ctr", "hmac-sha2-256"]
        );
    }

    /// <summary>
    /// 3DES gets new keys after 64 MiB in the direction that uses it; the other one keeps its limit.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_direction_with_triple_des_has_its_own_limit(bool toHost)
    {
        const long most = 64 * 1024 * 1024;
        var policy = new RekeyPolicy(TimeProvider.System);
        using var host = new ScriptedHost();
        host.Init = toHost
            ? host.Init with
            {
                CiphersToHost = ["3des-cbc"],
            }
            : host.Init with
            {
                CiphersToClient = ["3des-cbc"],
            };
        await using var attempt = new Attempt(host.Near, Offers.Create(allowWeak: true))
        {
            Policy = policy,
        };
        var playing = host.PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();

        Assert.False(policy.IsDue(new Traffic(1, most - 1)));
        Assert.Equal(toHost, policy.IsDue(new Traffic(1, most)));
        Assert.True(policy.IsDue(new Traffic(1, 16 * most)));
        policy.Received(new Traffic(1, most - 1));
        Assert.False(policy.IsDue(default));
        policy.Received(new Traffic(1, most));
        Assert.Equal(!toHost, policy.IsDue(default));
        policy.Received(new Traffic(1, 16 * most));
        Assert.True(policy.IsDue(default));
    }

    private static void AssertOffersOnly(KeyExchangeInit init, string[] names) =>
        Assert.Empty(Names(init).Except(names));

    private static IEnumerable<string> Names(KeyExchangeInit init) =>
        [
            .. init.KeyExchanges,
            .. init.HostKeys,
            .. init.CiphersToHost,
            .. init.CiphersToClient,
            .. init.MacsToHost,
            .. init.MacsToClient,
        ];

    private static Task SendAsync(MessageLink link, int number) =>
        link.SendAsync(
                OpenLink.Data(number, 3_000),
                static (ref writer, message) => writer.Bytes(message),
                CancellationToken.None
            )
            .AsTask();

    /// <returns>The failure, and what the client sent after its <c>KEXINIT</c> and its value.</returns>
    private static async Task<(SshException Failure, List<byte> Sent)> RefusedAsync(
        ScriptedHost host,
        bool allowed
    )
    {
        var asked = false;
        await using var attempt = new Attempt(
            host.Near,
            allowed ? Offers.Create(allowWeak: true) : null
        )
        {
            Decide = (_, _) =>
            {
                asked = true;
                return Task.CompletedTask;
            },
        };
        var playing = PlayAsync();

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        await attempt.DisposeAsync();
        Assert.False(asked);
        return (failure, await playing);

        async Task<List<byte>> PlayAsync()
        {
            await host.StartAsync();
            if (host.ShownKey is not null)
            {
                await host.ReplyAsync();
            }
            return await host.ReadToEndAsync();
        }
    }
}
