using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>New keys with a host that breaks the rules, never finishes or never stops.</summary>
public sealed class NewKeysAttackTests
{
    private const byte _unknown = 192;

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

    /// <summary>
    /// The connection ends, the send flow with it, and the host gets nothing after the violation:
    /// <paramref name="sent"/> is all it sees of us.
    /// </summary>
    [Theory]
    [InlineData("another key", new byte[] { 20, 30 })]
    [InlineData("a wrong signature", new byte[] { 20, 30 })]
    [InlineData("another key exchange", new byte[] { 20 })]
    [InlineData("another cipher", new byte[] { 20 })]
    [InlineData("another host key algorithm", new byte[] { 20 })]
    [InlineData("data after KEXINIT", new byte[] { 20, 30 })]
    [InlineData("data after the reply", new byte[] { 20, 30, 21 })]
    [InlineData("a second KEXINIT", new byte[] { 20, 30 })]
    [InlineData("NEWKEYS after KEXINIT", new byte[] { 20, 30 })]
    [InlineData("a second reply", new byte[] { 20, 30, 21 })]
    [InlineData("an unknown message", new byte[] { 20, 30 })]
    [InlineData("a login message", new byte[] { 20, 30 })]
    [InlineData("a damaged KEXINIT", new byte[] { 20 })]
    [InlineData("NEWKEYS alone", new byte[] { })]
    [InlineData("a reply alone", new byte[] { })]
    public async Task A_broken_rule_ends_the_connection(string violation, byte[] sent)
    {
        await using var open = await OpenLink.CreateAsync();
        var host = open.Host;
        var reading = open.ReadAsync();
        var seen = PlayAsync();

        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());

        open.Link.Close();
        await Assert.ThrowsAsync<IOException>(() => open.SendAsync(1).Bounded());
        Assert.Equal(sent, await seen.Bounded());

        async Task<List<byte>> PlayAsync()
        {
            switch (violation)
            {
                case "another key":
                    host.ChangeKey();
                    break;
                case "a wrong signature":
                    host.ChangeHash = hash => [.. hash[..^1], (byte)(hash[^1] ^ 1)];
                    break;
                case "another key exchange":
                    host.Init = host.Init with { KeyExchanges = ["ecdh-sha2-nistp256"] };
                    break;
                case "another cipher":
                    host.Init = host.Init with { CiphersToClient = ["aes128-ctr"] };
                    break;
                case "another host key algorithm":
                    host.Init = host.Init with { HostKeys = ["ssh-ed25519"] };
                    break;
                case "NEWKEYS alone":
                    await host.SendAsync([MessageType.NewKeys]);
                    return await host.ReadToEndAsync();
                case "a reply alone":
                    await host.SendAsync([MessageType.ExchangeReply]);
                    return await host.ReadToEndAsync();
                case "a damaged KEXINIT":
                    await host.SendAsync([MessageType.KeyExchangeInit, 0]);
                    return await host.ReadToEndAsync();
            }
            await host.SendInitAsync();
            var early = violation switch
            {
                "data after KEXINIT" => OpenLink.Data(0),
                "a second KEXINIT" => [MessageType.KeyExchangeInit],
                "NEWKEYS after KEXINIT" => [MessageType.NewKeys],
                "an unknown message" => [_unknown],
                "a login message" => [MessageType.LoginSuccess],
                _ => (byte[]?)null,
            };
            if (early is not null)
            {
                await host.SendAsync(early);
                return await host.ReadToEndAsync();
            }
            var first = await host.ReadAnyAsync();
            Assert.Equal(MessageType.KeyExchangeInit, first[0]);
            host.TakeInit(first);
            if (sent.Length == 1)
            {
                return [first[0], .. await host.ReadToEndAsync()];
            }
            await host.ReplyAsync();
            if (violation == "data after the reply")
            {
                await host.SendAsync(OpenLink.Data(0));
            }
            if (violation == "a second reply")
            {
                await host.SendAsync([MessageType.ExchangeReply]);
            }
            return
            [
                MessageType.KeyExchangeInit,
                MessageType.ExchangeInit,
                .. await host.ReadToEndAsync(),
            ];
        }
    }

    /// <summary>Only the first <c>KEXINIT</c> decides; a strict client would start again at 0.</summary>
    [Fact]
    public async Task A_later_marker_does_not_make_the_connection_strict()
    {
        await using var open = await OpenLink.CreateAsync(strict: false);
        var reading = open.ReadAsync();
        open.Host.Init = open.Host.Init with
        {
            KeyExchanges = [open.Host.KeyExchange, "kex-strict-s", "kex-strict-s-v00@openssh.com"],
        };

        await open.Host.RenewAsync();

        await open.Host.SendAsync(OpenLink.Data(1));
        Assert.Equal(1, await reading.Bounded());
        await open.SendAsync(2).Bounded();
        Assert.Equal(2, await open.HostReadAsync());
    }

    /// <summary>The host guesses a key exchange that is not the one in use, so its packet is dropped.</summary>
    [Fact]
    public async Task A_wrong_guess_of_the_host_is_dropped_in_a_later_exchange()
    {
        await using var open = await OpenLink.CreateAsync();
        var reading = open.ReadAsync();
        open.Host.Init = open.Host.Init with
        {
            KeyExchanges = ["mock", open.Host.KeyExchange],
            FirstPacketFollows = true,
        };
        await open.Host.SendInitAsync();
        await open.Host.SendAsync([MessageType.ExchangeReply, 1, 2, 3]);
        await open.Host.ReadInitAsync();
        await open.Host.ReplyAsync();
        await open.Host.NewKeysAsync();

        await open.Host.SendAsync(OpenLink.Data(1));
        Assert.Equal(1, await reading.Bounded());
        await open.SendAsync(2).Bounded();
        Assert.Equal(2, await open.HostReadAsync());
    }

    /// <summary>The bound is for one exchange, not for the connection.</summary>
    [Fact]
    public async Task A_flood_during_an_exchange_ends_the_connection()
    {
        await using var open = await OpenLink.CreateAsync();
        var reading = open.ReadAsync();
        for (var round = 0; round < 2; round++)
        {
            await open.Host.SendInitAsync();
            await FloodAsync(KeyExchange.MostExtras);
            await open.Host.ReadInitAsync();
            await open.Host.ReplyAsync();
            await open.Host.NewKeysAsync();
        }
        await open.Host.SendAsync(OpenLink.Data(1));
        Assert.Equal(1, await reading.Bounded());

        var ended = open.ReadAsync();
        await open.Host.SendInitAsync();
        await FloodAsync(KeyExchange.MostExtras + 1);

        await Assert.ThrowsAsync<ProtocolException>(() => ended.Bounded());

        async Task FloodAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                await open.Host.SendAsync(_ignore);
            }
        }
    }

    [Fact]
    public async Task A_flood_before_the_reply_ends_a_first_exchange_that_is_not_strict()
    {
        using var host = OpenLink.CreateHost(strict: false);
        await using var attempt = new Attempt(host.Near);
        var playing = ScriptedHost.EndedAsync(PlayAsync());

        await Assert.ThrowsAsync<ProtocolException>(() => attempt.ExchangeAsync().Beside(playing));

        await attempt.DisposeAsync();
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            for (var i = 0; i <= KeyExchange.MostExtras; i++)
            {
                await host.SendAsync(_ignore);
            }
        }
    }

    [Fact]
    public async Task A_host_cannot_fill_the_log()
    {
        var lines = 0;
        var log = new TestLog { Logged = _ => lines++ };
        await using var open = await OpenLink.CreateAsync(log: log);
        var before = lines;
        var reading = open.ReadAsync();
        for (var i = 0; i < 2 * HostNotes.MostLines; i++)
        {
            await open.Host.SendAsync(
                i % 2 == 0 ? _debug : [MessageType.Unimplemented, 0, 0, 0, 1]
            );
        }
        await open.Host.SendAsync(OpenLink.Data(1));

        await reading.Bounded();

        Assert.Equal(HostNotes.MostLines + 1, lines - before);
    }

    /// <summary>It is no broken rule, whatever goes on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_disconnect_is_a_lost_connection(bool during)
    {
        await using var open = await OpenLink.CreateAsync();
        var reading = open.ReadAsync();
        if (during)
        {
            await open.Host.SendInitAsync();
        }

        await open.Host.SendAsync([
            MessageType.Disconnect,
            0,
            0,
            0,
            11,
            .. Wired.Strings("mock"u8.ToArray(), []),
        ]);

        var failure = await Assert.ThrowsAsync<SshException>(() => reading.Bounded());
        Assert.Equal(SshFailure.ConnectionLost, failure.Failure);
        Assert.DoesNotContain("not verified", failure.Message);
    }

    /// <summary>Before the first new keys anyone in the middle can write one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_text_of_a_disconnect_before_the_first_keys_is_not_verified(bool strict)
    {
        using var host = OpenLink.CreateHost(strict);
        await using var attempt = new Attempt(host.Near);
        var playing = PlayAsync();

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        await playing.Bounded();
        Assert.Equal(SshFailure.ConnectionLost, failure.Failure);
        Assert.Contains("not verified", failure.Message);
        Assert.Contains("mock", failure.Message);

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.SendAsync([
                MessageType.Disconnect,
                0,
                0,
                0,
                11,
                .. Wired.Strings("mock"u8.ToArray(), []),
            ]);
        }
    }

    /// <summary>Closing ends a message that is held and a read that waits.</summary>
    [Fact]
    public async Task Closing_ends_both_flows()
    {
        await using var open = await OpenLink.CreateAsync(
            policy: new RekeyPolicy(TimeProvider.System) { MostPackets = 1 }
        );
        var reading = open.ReadAsync();
        var held = open.SendAsync(1);
        await open.Host.ReadInitAsync();

        open.Link.Close();

        await Assert.ThrowsAnyAsync<IOException>(() => reading.Bounded());
        await Assert.ThrowsAsync<IOException>(() => held.Bounded());
        await Assert.ThrowsAsync<IOException>(() => open.ReadAsync().Bounded());
    }
}
