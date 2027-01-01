using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>What a host may send when. The tables are the design's, "Messages accepted by phase".</summary>
public sealed class PhaseTests
{
    private static readonly int[] _connection =
    [
        .. Enumerable.Range(80, 3),
        .. Enumerable.Range(90, 11),
    ];

    /// <summary>Types with a meaning, and those of the key exchanges.</summary>
    private static readonly int[] _known =
    [
        .. Enumerable.Range(1, 7),
        .. Enumerable.Range(20, 34),
        60,
        61,
        .. Enumerable.Range(63, 4),
        .. _connection,
    ];

    [Fact]
    public void Each_phase_allows_its_messages_and_no_other()
    {
        Check(Phase.FirstExchange, [1, 2, 3, 4, 20, 21, 31]);
        Check(Phase.StrictExchange, [1, 21, 31]);
        Check(Phase.Login, [1, 2, 3, 4, 6, 7, 20, 51, 52, 53, 60, 61, 64, 65]);
        Check(Phase.NewExchange, [1, 2, 3, 4, 21, 31]);
        Check(
            Phase.Open,
            [1, 2, 3, 4, 20, .. _connection, .. Enumerable.Range(0, 256).Except(_known)]
        );
        Check((Phase)99, []);

        static void Check(Phase phase, int[] allowed) =>
            Assert.Equal(
                allowed.Order(),
                Enumerable.Range(0, 256).Where(type => phase.Allows((byte)type))
            );
    }

    [Theory]
    [InlineData(MessageType.ServiceAccept)]
    [InlineData(MessageType.ExtensionInfo)]
    [InlineData(MessageType.LoginSuccess)]
    [InlineData(MessageType.KerberosError)]
    [InlineData(MessageType.ExchangeReply)]
    public async Task A_login_message_after_the_login_ends_the_connection(byte type)
    {
        await using var open = await OpenLink.CreateAsync();
        var reading = open.ReadAsync();

        await open.Host.SendAsync([type]);

        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        // Nothing behind it is read.
        await open.Host.SendAsync(OpenLink.Data(1));
        await Assert.ThrowsAsync<IOException>(() => open.ReadAsync().Bounded());
    }

    /// <summary>It gets an answer from the code above.</summary>
    [Fact]
    public async Task An_unknown_message_after_the_login_is_handed_on()
    {
        await using var open = await OpenLink.CreateAsync();
        await open.Host.SendAsync([192, 7]);

        var message = await open.Link.ReadAsync(CancellationToken.None).AsTask().Bounded();

        Assert.Equal([192, 7], message.ToArray());
    }

    [Theory]
    [InlineData(MessageType.ChannelData)]
    [InlineData(MessageType.GlobalRequest)]
    [InlineData((byte)192)]
    public async Task A_message_of_the_connection_before_the_login_ends_it(byte type)
    {
        using var host = OpenLink.CreateHost();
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
            await host.SendAsync([type]);
        }
    }

    [Fact]
    public async Task The_bounds_before_the_login_end_with_it()
    {
        await using var open = await OpenLink.CreateAsync();
        for (var i = 0; i <= PacketReader.MostLoginPackets; i++)
        {
            await open.Host.SendAsync(OpenLink.Data(i));
            Assert.Equal(i, await open.ReadAsync());
        }
    }

    /// <summary>A password must not go out before the keys, whatever the code above does.</summary>
    [Fact]
    public async Task Nothing_goes_through_before_the_first_keys()
    {
        var (near, far) = DuplexStream.Create();
        await using var _ = far;
        using var link = new MessageLink(
            near,
            new Versions(default, default),
            new Offers(),
            new TestLog(),
            TimeProvider.System
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            link.SendAsync(0, static (ref writer, _) => writer.Byte(1), CancellationToken.None)
                .AsTask()
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            link.ReadAsync(CancellationToken.None).AsTask()
        );
        Assert.Throws<InvalidOperationException>(link.LoggedIn);

        link.Close();
        Assert.Equal(0, await far.ReadAsync(new byte[1], TestContext.Current.CancellationToken));
    }
}
