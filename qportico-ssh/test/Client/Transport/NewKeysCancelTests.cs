using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// A caller that gives up. Either its message was not sent and the connection goes on, or its message
/// goes out as a whole, also when a host takes nothing for a while.
/// </summary>
public sealed class NewKeysCancelTests
{
    private readonly ManualTime _time = new();

    [Fact]
    public async Task A_cancel_while_our_KEXINIT_goes_out_leaves_the_connection_usable()
    {
        await using var open = await FillAsync();
        using var cancel = new CancellationTokenSource();
        var given = open.SendWithAsync(1, cancel.Token);
        Assert.False(given.IsCompleted);

        await cancel.CancelAsync();

        // The host still takes nothing, and the caller is free.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given.Bounded());
        var next = open.SendAsync(2);
        var reading = open.ReadAsync();
        Assert.Equal(0, await open.HostReadAsync());
        await open.Host.AnswerAsync();
        Assert.Equal(2, await open.HostReadAsync());
        await next.Bounded();
        await open.Host.SendAsync(OpenLink.Data(3));
        Assert.Equal(3, await reading.Bounded());
    }

    /// <summary>The write has no cancel of its own, so the end of the connection must end it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_end_of_the_connection_ends_our_KEXINIT_and_who_waits_for_it(bool closed)
    {
        await using var open = await FillAsync();
        using var cancel = new CancellationTokenSource();
        var given = open.SendWithAsync(1, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given.Bounded());
        var next = open.SendAsync(2);
        Assert.False(next.IsCompleted);

        if (closed)
        {
            open.Link.Close();
        }
        else
        {
            open.Host.HangUp();
        }

        await Assert.ThrowsAsync<IOException>(() => next.Bounded());
        var failure = await Assert.ThrowsAsync<IOException>(() => open.SendAsync(3).Bounded());
        if (!closed)
        {
            // The caller that saw the failure has gone, so the next one gets the cause.
            Assert.IsType<IOException>(failure.InnerException);
        }
    }

    /// <summary>The host is not blamed for a caller that gave up: the time runs all the same.</summary>
    [Fact]
    public async Task A_host_that_takes_nothing_is_still_late_after_a_cancel()
    {
        await using var open = await FillAsync();
        using var cancel = new CancellationTokenSource();
        var given = open.SendWithAsync(1, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given.Bounded());
        var next = open.SendAsync(2);

        _time.Advance(ExchangeDeadline.MostTime);

        var failure = await Assert.ThrowsAsync<ProtocolException>(() => next.Bounded());
        Assert.Contains("300 s", failure.Message);
    }

    /// <summary>
    /// The cancel comes when the message has its turn and nothing is sealed yet: the client reads the
    /// clock just then, to see whether new keys are due.
    /// </summary>
    [Fact]
    public async Task A_cancel_at_the_moment_of_the_turn_sends_nothing_and_ends_nothing()
    {
        await using var open = await OpenLink.CreateAsync(_time);
        using var cancel = new CancellationTokenSource();
        _time.NextRead = cancel.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            open.SendWithAsync(1, cancel.Token).Bounded()
        );

        await open.SendAsync(2).Bounded();
        Assert.Equal(2, await open.HostReadAsync());
    }

    /// <summary>The cancel comes while the message is written into its packet.</summary>
    [Fact]
    public async Task A_cancel_after_that_is_too_late()
    {
        await using var open = await OpenLink.CreateAsync(_time);
        using var cancel = new CancellationTokenSource();

        await open
            .Link.SendAsync(
                cancel,
                static (ref writer, cancel) =>
                {
                    cancel.Cancel();
                    writer.Bytes(OpenLink.Data(1));
                },
                cancel.Token
            )
            .AsTask()
            .Bounded();

        await open.SendAsync(2).Bounded();
        Assert.Equal(1, await open.HostReadAsync());
        Assert.Equal(2, await open.HostReadAsync());
    }

    [Theory]
    [InlineData("the host takes it")]
    [InlineData("we close")]
    [InlineData("the host hangs up")]
    public async Task A_canceled_message_on_its_way_goes_out_or_ends_with_the_connection(string end)
    {
        await using var open = await OpenLink.CreateAsync(_time, room: 1);
        await open.SendAsync(0).Bounded();
        using var cancel = new CancellationTokenSource();
        var given = open.SendWithAsync(1, cancel.Token);

        await cancel.CancelAsync();

        Assert.False(given.IsCompleted);
        if (end == "the host takes it")
        {
            Assert.Equal(0, await open.HostReadAsync());
            await given.Bounded();
            Assert.Equal(1, await open.HostReadAsync());
            await open.SendAsync(2).Bounded();
            Assert.Equal(2, await open.HostReadAsync());
            return;
        }
        if (end == "we close")
        {
            open.Link.Close();
        }
        else
        {
            open.Host.HangUp();
        }
        await Assert.ThrowsAsync<IOException>(() => given.Bounded());
    }

    /// <summary>Before the login has ended nobody closes the connection for a canceled attempt.</summary>
    [Fact]
    public async Task A_cancel_during_the_login_ends_a_message_that_the_host_does_not_take()
    {
        using var host = OpenLink.CreateHost(room: 1);
        await using var attempt = new Attempt(host.Near);
        var playing = PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);
        await playing.Bounded();
        await SendAsync(CancellationToken.None).Bounded();
        using var cancel = new CancellationTokenSource();
        var given = SendAsync(cancel.Token);
        Assert.False(given.IsCompleted);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => given.Bounded());

        Task SendAsync(CancellationToken token) =>
            attempt
                .Link.SendAsync(
                    Service.Login,
                    static (ref writer, name) => Service.WriteRequest(ref writer, name),
                    token
                )
                .AsTask();

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            await host.NewKeysAsync();
        }
    }

    /// <summary>Connects, fills the way to the host with message 0, and makes new keys due.</summary>
    private async Task<OpenLink> FillAsync()
    {
        var open = await OpenLink.CreateAsync(_time, room: 1);
        await open.SendAsync(0).Bounded();
        _time.Advance(TimeSpan.FromHours(1));
        return open;
    }
}
