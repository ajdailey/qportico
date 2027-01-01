using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// The exchange with a host the test plays, over a stream in memory: nothing here knows of a socket.
/// </summary>
public sealed class KeyExchangeTests
{
    private const string _chaCha = "chacha20-poly1305@openssh.com";

    private static readonly byte[] _ignore =
    [
        MessageType.Ignore,
        .. Wired.Strings("mock"u8.ToArray()),
    ];

    private static readonly byte[] _debug =
    [
        MessageType.Debug,
        1,
        .. Wired.Strings("mock"u8.ToArray(), []),
    ];

    private static readonly byte[] _unimplemented = [MessageType.Unimplemented, 0, 0, 0, 1];

    private static readonly byte[] _disconnect =
    [
        MessageType.Disconnect,
        0,
        0,
        0,
        11,
        .. Wired.Strings("bye\nmock"u8.ToArray(), []),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task An_honest_host_accepts_the_service_over_the_new_keys(int chunk)
    {
        using var host = new ScriptedHost(chunk);
        PublicKey? decided = null;
        await using var attempt = new Attempt(host.Near)
        {
            Decide = (host, _) =>
            {
                decided = host.Key;
                return Task.CompletedTask;
            },
        };
        var playing = host.PlayAsync();

        var result = await attempt.ExchangeAsync().Beside(playing);

        Assert.Equal("ssh-userauth", await attempt.RequestServiceAsync().Beside(playing));
        await playing.Bounded();
        Assert.Equal(host.PublicKey, result.HostKey.Blob.ToArray());
        Assert.Same(result.HostKey, decided);
        Assert.Equal("curve25519-sha256", result.Algorithms.KeyExchange);
        Assert.Equal(32, result.SessionId.Length);
    }

    /// <summary>
    /// The exchange works in both forms, and in the strict one the numbers start at 0: with
    /// ChaCha20-Poly1305 a wrong number opens nothing.
    /// </summary>
    [Theory]
    [InlineData(true, _chaCha)]
    [InlineData(true, "aes256-ctr")]
    [InlineData(false, "aes256-ctr")]
    public async Task The_numbers_after_new_keys_follow_the_form_agreed_on(
        bool strict,
        string cipher
    )
    {
        using var host = new ScriptedHost { Strict = strict };
        host.Init = host.Init with
        {
            KeyExchanges = strict ? host.Init.KeyExchanges : [host.KeyExchange],
            CiphersToHost = [cipher],
            CiphersToClient = [cipher],
        };
        await using var attempt = new Attempt(host.Near);
        var playing = host.PlayAsync();

        await attempt.ExchangeAsync().Beside(playing);

        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Messages_in_between_mean_nothing_without_a_strict_exchange(int place)
    {
        using var host = CreateHost(strict: false);
        await using var attempt = new Attempt(host.Near);
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
        var playing = PlayWithExtrasAsync(host, place, _ignore, _debug, _unimplemented);
#pragma warning restore CA2025

        await attempt.ExchangeAsync().Beside(playing);

        await playing.Bounded();
    }

    /// <summary>Terrapin puts such a message in to shift the numbers.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    public async Task Messages_in_between_end_a_strict_exchange(int place, int message)
    {
        using var host = new ScriptedHost();
        var decided = false;
        await using var attempt = new Attempt(host.Near)
        {
            Decide = (_, _) =>
            {
                decided = true;
                return Task.CompletedTask;
            },
        };
        byte[][] messages = [_ignore, _debug, _unimplemented];
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
        var playing = ScriptedHost.EndedAsync(PlayWithExtrasAsync(host, place, messages[message]));
#pragma warning restore CA2025

        await Assert.ThrowsAsync<ProtocolException>(() => attempt.ExchangeAsync().Beside(playing));

        await attempt.DisposeAsync();
        await playing;
        // The third place is after the reply.
        Assert.Equal(place == 2, decided);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task A_disconnect_is_a_lost_connection_with_its_text(int place, bool strict)
    {
        using var host = CreateHost(strict);
        await using var attempt = new Attempt(host.Near);
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
        var playing = ScriptedHost.EndedAsync(PlayWithExtrasAsync(host, place, _disconnect));
#pragma warning restore CA2025

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        Assert.Equal(SshFailure.ConnectionLost, failure.Failure);
        Assert.EndsWith("(11): bye\uFFFDmock", failure.Message);
        await attempt.DisposeAsync();
        await playing;
    }

    /// <summary>Everything the signature covers, and the signature: no question, and no keys.</summary>
    [Theory]
    [InlineData("hash")]
    [InlineData("signature")]
    [InlineData("algorithm")]
    [InlineData("version")]
    [InlineData("init")]
    public async Task A_wrong_signature_ends_the_attempt_before_the_key_is_shown(string damage)
    {
        using var host = new ScriptedHost
        {
            ChangeHash = hash => damage == "hash" ? [.. hash[..^1], (byte)(hash[^1] ^ 1)] : hash,
            ChangeSignature = signature =>
                damage switch
                {
                    "signature" => [.. signature[..^1], (byte)(signature[^1] ^ 1)],
                    "algorithm" =>
                    [
                        .. signature[..("ecdsa-sha2-nistp256"u8.Length + 1)],
                        .. "384"u8,
                        .. signature[("ecdsa-sha2-nistp256"u8.Length + 4)..],
                    ],
                    _ => signature,
                },
        };
        var asked = false;
        await using var attempt = new Attempt(host.Near)
        {
            OurVersion = damage == "version" ? "SSH-2.0-Other"u8.ToArray() : null,
            Decide = (_, _) =>
            {
                asked = true;
                return Task.CompletedTask;
            },
        };
        var playing = PlayAsync();

        await Assert.ThrowsAsync<ProtocolException>(() => attempt.ExchangeAsync().Beside(playing));

        await attempt.DisposeAsync();
        await playing;
        Assert.False(asked);

        async Task PlayAsync()
        {
            await host.StartAsync();
            if (damage == "init")
            {
                // The host signs another list than it sent, as if someone had changed it on its way.
                host.ForgetInit();
            }
            await host.ReplyAsync();
            await host.ExpectEndAsync();
        }
    }

    /// <summary>The value enters the hash as sent, and each family checks it first.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public async Task A_public_value_of_another_length_ends_the_attempt(int length)
    {
        using var host = new ScriptedHost { ChangeValue = _ => new byte[length] };
        await using var attempt = new Attempt(host.Near);
        var playing = ScriptedHost.EndedAsync(host.PlayAsync());

        await Assert.ThrowsAsync<ProtocolException>(() => attempt.ExchangeAsync().Beside(playing));

        await attempt.DisposeAsync();
        await playing;
    }

    /// <summary>One packet is dropped unread, whatever it is; it still has its number.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_wrong_guess_drops_the_next_packet(bool strict)
    {
        using var host = CreateHost(strict);
        host.Init = host.Init with { FirstPacketFollows = true };
        await using var attempt = new Attempt(host.Near);
        var playing = PlayAsync();

        await attempt.ExchangeAsync().Beside(playing);

        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.SendAsync([MessageType.ExchangeReply, 1, 2, 3]);
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.AcceptAsync();
        }
    }

    [Fact]
    public async Task A_second_packet_after_a_wrong_guess_is_not_dropped()
    {
        using var host = new ScriptedHost();
        host.Init = host.Init with { FirstPacketFollows = true };
        await using var attempt = new Attempt(host.Near);
        var playing = ScriptedHost.EndedAsync(PlayAsync());

        await Assert.ThrowsAsync<ProtocolException>(() => attempt.ExchangeAsync().Beside(playing));

        await attempt.DisposeAsync();
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.SendAsync([MessageType.ExchangeReply, 1, 2, 3]);
            await host.SendAsync([MessageType.ExchangeReply, 1, 2, 3]);
            await host.ReplyAsync();
        }
    }

    /// <summary>Another message than the one that is due, for each step of the host.</summary>
    [Theory]
    [InlineData(0, MessageType.NewKeys)]
    [InlineData(0, MessageType.ServiceAccept)]
    [InlineData(0, MessageType.LoginSuccess)]
    [InlineData(1, MessageType.NewKeys)]
    [InlineData(1, MessageType.KeyExchangeInit)]
    [InlineData(1, MessageType.LoginSuccess)]
    [InlineData(2, MessageType.ExchangeReply)]
    [InlineData(2, MessageType.ExtensionInfo)]
    [InlineData(2, MessageType.LoginSuccess)]
    public async Task A_message_out_of_order_ends_the_attempt(int place, byte type)
    {
        foreach (var strict in new[] { true, false })
        {
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var host = CreateHost(strict);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            await using var attempt = new Attempt(host.Near);
#pragma warning restore CA2000
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
            var playing = ScriptedHost.EndedAsync(PlayWithExtrasAsync(host, place, [type]));
#pragma warning restore CA2025

            await Assert.ThrowsAsync<ProtocolException>(() =>
                attempt.ExchangeAsync().Beside(playing)
            );

            await attempt.DisposeAsync();
            await playing;
        }
    }

    [Fact]
    public async Task No_secret_is_left_after_the_exchange()
    {
        var made = new List<Secret>();
        using var host = new ScriptedHost();
        await using var attempt = new Attempt(host.Near)
        {
            // Only our own: the host's are made in its flow.
            CreateAgreement = name =>
            {
                Secret.Made = made.Add;
                try
                {
                    return KeyAgreement.Create(name);
                }
                finally
                {
                    Secret.Made = null;
                }
            },
            Decide = (_, _) =>
            {
                // The user can take long, and the private key is no longer needed.
                Assert.Throws<ObjectDisposedException>(() => Assert.Single(made).Array);
                return Task.CompletedTask;
            },
        };
        var playing = host.PlayAsync();

        await attempt.ExchangeAsync().Beside(playing);

        await attempt.RequestServiceAsync().Beside(playing);
        await playing.Bounded();
    }

    private static ScriptedHost CreateHost(bool strict)
    {
        var host = new ScriptedHost { Strict = strict };
        if (!strict)
        {
            host.Init = host.Init with { KeyExchanges = [host.KeyExchange] };
        }
        return host;
    }

    /// <summary>
    /// Plays an exchange with messages before the <c>KEXINIT</c> (0), before the reply (1) or before
    /// <c>NEWKEYS</c> (2).
    /// </summary>
    private static async Task PlayWithExtrasAsync(
        ScriptedHost host,
        int place,
        params byte[][] extras
    )
    {
        await host.StartAsync(place == 0 ? extras : []);
        await SendAsync(1);
        await host.ReplyAsync();
        await SendAsync(2);
        await host.NewKeysAsync();

        async Task SendAsync(int at)
        {
            foreach (var extra in at == place ? extras : [])
            {
                await host.SendAsync(extra);
            }
        }
    }
}
