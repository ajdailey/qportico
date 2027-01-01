using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Math;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// First exchanges with a dishonest host, for each key exchange. The host signs what it sends, so
/// only the check of the value can refuse it; nobody is asked, and nothing is sent after it.
/// </summary>
public sealed class ExchangeValueTests
{
    private static readonly byte[] _ignore =
    [
        MessageType.Ignore,
        .. Wired.Strings("mock"u8.ToArray()),
    ];

    [Theory]
    [InlineData("mlkem768x25519-sha256", "empty", "bytes")]
    [InlineData("mlkem768x25519-sha256", "shorter", "bytes")]
    [InlineData("mlkem768x25519-sha256", "longer", "bytes")]
    [InlineData("mlkem768x25519-sha256", "zeros", "low order")]
    [InlineData("sntrup761x25519-sha512", "empty", "bytes")]
    [InlineData("sntrup761x25519-sha512", "shorter", "bytes")]
    [InlineData("sntrup761x25519-sha512", "longer", "bytes")]
    [InlineData("sntrup761x25519-sha512", "zeros", "low order")]
    [InlineData("curve25519-sha256", "empty", "bytes")]
    [InlineData("curve25519-sha256", "shorter", "bytes")]
    [InlineData("curve25519-sha256", "longer", "bytes")]
    [InlineData("curve25519-sha256", "zeros", "low order")]
    [InlineData("curve25519-sha256", "one", "low order")]
    [InlineData("ecdh-sha2-nistp256", "empty", "uncompressed")]
    [InlineData("ecdh-sha2-nistp256", "shorter", "uncompressed")]
    [InlineData("ecdh-sha2-nistp256", "longer", "uncompressed")]
    [InlineData("ecdh-sha2-nistp256", "zeros", "uncompressed")]
    [InlineData("ecdh-sha2-nistp256", "off the curve", "not on")]
    [InlineData("ecdh-sha2-nistp384", "shorter", "uncompressed")]
    [InlineData("ecdh-sha2-nistp384", "off the curve", "not on")]
    [InlineData("ecdh-sha2-nistp521", "longer", "uncompressed")]
    [InlineData("ecdh-sha2-nistp521", "off the curve", "not on")]
    [InlineData("diffie-hellman-group14-sha256", "empty", "range")]
    [InlineData("diffie-hellman-group14-sha256", "one", "range")]
    [InlineData("diffie-hellman-group14-sha256", "p - 1", "range")]
    [InlineData("diffie-hellman-group14-sha256", "p", "range")]
    [InlineData("diffie-hellman-group16-sha512", "one", "range")]
    [InlineData("diffie-hellman-group16-sha512", "p - 1", "range")]
    [InlineData("diffie-hellman-group16-sha512", "p", "range")]
    public async Task A_value_no_host_computes_ends_the_attempt(
        string keyExchange,
        string value,
        string reason
    )
    {
        using var host = new ScriptedHost
        {
            KeyExchange = keyExchange,
            ChangeValue = own => Change(own, keyExchange, value),
        };
        host.Init = host.Init with { KeyExchanges = [keyExchange, "kex-strict-s"] };

        var failure = await RefusedAsync(host);

        Assert.Contains(reason, failure.Message);
    }

    /// <summary>The signature is right for the hash, and the key is not the one shown.</summary>
    [Fact]
    public async Task A_signature_by_another_key_ends_the_attempt()
    {
        using var other = new ScriptedHost();
        using var host = new ScriptedHost { ShownKey = other.OwnKey };

        await RefusedAsync(host);
    }

    [Fact]
    public async Task Empty_lists_have_nothing_in_common()
    {
        using var any = new ScriptedHost();
        var full = any.Init;
        KeyExchangeInit[] offers =
        [
            full with
            {
                KeyExchanges = [],
            },
            full with
            {
                HostKeys = [],
            },
            full with
            {
                CiphersToHost = [],
            },
            full with
            {
                CiphersToClient = [],
            },
            full with
            {
                MacsToHost = [],
            },
            full with
            {
                MacsToClient = [],
            },
            full with
            {
                CompressionToHost = [],
            },
            full with
            {
                CompressionToClient = [],
            },
        ];
        foreach (var offer in offers)
        {
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var host = new ScriptedHost { Init = offer };
            await using var attempt = new Attempt(host.Near);
#pragma warning restore CA2000
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
            var seen = PlayAsync(host);
#pragma warning restore CA2025

            var failure = await Assert.ThrowsAsync<SshException>(() =>
                attempt.ExchangeAsync().Bounded()
            );

            Assert.Equal(SshFailure.NoCommonAlgorithm, failure.Failure);
            await attempt.DisposeAsync();
            Assert.Empty(await seen);
        }

        static async Task<List<byte>> PlayAsync(ScriptedHost host)
        {
            await host.StartAsync();
            return await host.ReadToEndAsync();
        }
    }

    /// <summary>
    /// A guess with our first names is right, so the packet behind it counts: here one that is not
    /// allowed, and must not be dropped.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_right_guess_is_not_dropped(bool honest)
    {
        using var host = new ScriptedHost();
        host.Init = host.Init with { FirstPacketFollows = true };
        await using var attempt = new Attempt(
            host.Near,
            new Offers { KeyExchanges = [host.KeyExchange], HostKeys = ["ecdsa-sha2-nistp256"] }
        );
        var playing = ScriptedHost.EndedAsync(PlayAsync());

        if (honest)
        {
            await attempt.ExchangeAsync().Beside(playing);
            await attempt.RequestServiceAsync().Beside(playing);
        }
        else
        {
            await Assert.ThrowsAsync<ProtocolException>(() =>
                attempt.ExchangeAsync().Beside(playing)
            );
            await attempt.DisposeAsync();
        }
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            if (!honest)
            {
                await host.SendAsync(_ignore);
            }
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.AcceptAsync();
        }
    }

    /// <summary>It says that it is strict and goes on counting.</summary>
    [Fact]
    public async Task A_host_that_does_not_start_its_numbers_again_is_not_understood()
    {
        using var host = new ScriptedHost { Strict = false };
        await using var attempt = new Attempt(host.Near);
        var playing = ScriptedHost.EndedAsync(PlayAsync());
        await attempt.ExchangeAsync().Beside(playing);

        await Assert.ThrowsAsync<ProtocolException>(() =>
            attempt.RequestServiceAsync().Beside(playing)
        );

        await attempt.DisposeAsync();
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
            await host.SendAsync([
                MessageType.ServiceAccept,
                .. Wired.Strings("ssh-userauth"u8.ToArray()),
            ]);
            // With a plain MAC the client reads on up to the largest packet before it fails.
            await host.SendRawAsync(new byte[WireLimits.Packet + 64]);
        }
    }

    private static async Task<ProtocolException> RefusedAsync(ScriptedHost host)
    {
        var asked = false;
        await using var attempt = new Attempt(host.Near)
        {
            Decide = (_, _) =>
            {
                asked = true;
                return Task.CompletedTask;
            },
        };
        var playing = PlayAsync();

        var failure = await Assert.ThrowsAsync<ProtocolException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        await attempt.DisposeAsync();
        Assert.Empty(await playing);
        Assert.False(asked);
        return failure;

        async Task<List<byte>> PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            return await host.ReadToEndAsync();
        }
    }

    private static byte[] Change(byte[] own, string keyExchange, string value)
    {
        // A hybrid's answer has another length than the client's value.
        var length =
            keyExchange.StartsWith("mlkem", StringComparison.Ordinal) ? 1_088 + 32
            : keyExchange.StartsWith("sntrup", StringComparison.Ordinal) ? 1_039 + 32
            : own.Length;
        var prime = (
            keyExchange.Contains("group16", StringComparison.Ordinal)
                ? DHStandardGroups.rfc3526_4096
                : DHStandardGroups.rfc3526_2048
        ).P;
        return value switch
        {
            "empty" => [],
            "shorter" => [.. own.Concat(new byte[length]).Take(length - 1)],
            "longer" => [.. own.Concat(new byte[length]).Take(length + 1)],
            "zeros" => new byte[length],
            "one" => keyExchange.StartsWith("diffie", StringComparison.Ordinal)
                ? [1]
                : [1, .. new byte[length - 1]],
            "off the curve" => [.. own[..^1], (byte)(own[^1] ^ 1)],
            "p - 1" => prime.Subtract(BigInteger.One).ToByteArray(),
            "p" => prime.ToByteArray(),
            _ => throw new ArgumentException(value, nameof(value)),
        };
    }
}
