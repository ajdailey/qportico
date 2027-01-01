using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// How often a host may ask for new keys: each time costs us a computation with public keys.
/// </summary>
public sealed class NewKeysBudgetTests
{
    private const int _most = 10;
    private const int _bytesForOne = 500_000;
    private const byte _unknown = 192;

    /// <summary>Two for each of eleven requests stay below one step.</summary>
    private const int _little = 22_000;

    private static readonly TimeSpan _timeForOne = TimeSpan.FromSeconds(10);

    private readonly ManualTime _time = new();

    [Fact]
    public void A_host_can_ask_ten_times_at_once_and_no_more()
    {
        AssertLeft(new RekeyPolicy(_time), _most);
    }

    [Theory]
    [InlineData("sent")]
    [InlineData("received")]
    [InlineData("both")]
    [InlineData("time")]
    public void Each_step_of_data_and_each_ten_seconds_pay_for_one(string what)
    {
        var policy = new RekeyPolicy(_time);
        var sent = 0L;
        for (var i = 0; i < 200; i++)
        {
            switch (what)
            {
                case "sent":
                    sent += _bytesForOne;
                    break;
                case "received":
                    policy.ReceivedData(_bytesForOne);
                    break;
                case "both":
                    sent += _bytesForOne / 2;
                    policy.ReceivedData(_bytesForOne / 2);
                    break;
                case "time":
                    _time.Advance(_timeForOne);
                    break;
            }
            policy.HostAsks(sent);
        }

        // The first came with the budget full, so its payment was lost.
        AssertLeft(policy, _most - 1, sent);
    }

    [Fact]
    public void Less_than_a_full_step_pays_for_none()
    {
        var policy = new RekeyPolicy(_time);
        AssertLeft(policy, _most);
        policy.ReceivedData(_bytesForOne - 1);
        _time.Advance(_timeForOne - TimeSpan.FromTicks(1));
        AssertLeft(policy, 0);

        policy.ReceivedData(1);
        AssertLeft(policy, 1);
        _time.Advance(TimeSpan.FromTicks(1));
        AssertLeft(policy, 1);
    }

    /// <summary>A long quiet time or a large transfer is no stock for later.</summary>
    [Fact]
    public void The_budget_never_goes_above_ten()
    {
        var policy = new RekeyPolicy(_time);
        policy.HostAsks(0);
        policy.ReceivedData(100 * _bytesForOne);
        _time.Advance(TimeSpan.FromHours(1));

        AssertLeft(policy, _most, 100 * _bytesForOne);
    }

    /// <summary>
    /// What a host can send for nothing, or have us send, buys nothing. Data of a channel buys little:
    /// the window it uses is granted again.
    /// </summary>
    [Theory]
    [InlineData("IGNORE")]
    [InlineData("an unknown message")]
    [InlineData("an answer of ours")]
    [InlineData("data to us")]
    [InlineData("data to the host")]
    public async Task What_costs_a_host_little_does_not_let_it_ask_without_end(string filler)
    {
        await using var open = await OpenLink.CreateAsync(_time);
        byte[] message = filler switch
        {
            "data to us" or "data to the host" => OpenLink.Data(0, _little),
            "an unknown message" => [_unknown, .. Wired.Strings(new byte[_little])],
            _ => [MessageType.Ignore, .. Wired.Strings(new byte[_little])],
        };
        var reading = ReadToEndAsync(open);
        for (var i = 0; i < _most; i++)
        {
            await FillAsync();
            await open.Host.RenewAsync();
        }
        await FillAsync();

        await open.Host.SendInitAsync();

        await AssertRefusedAsync(open, reading);

        async Task FillAsync()
        {
            for (var i = 0; i < 2; i++)
            {
                if (filler is not ("an answer of ours" or "data to the host"))
                {
                    await open.Host.SendAsync(message);
                    continue;
                }
                await open
                    .Link.SendAsync(
                        message,
                        static (ref writer, bytes) => writer.Bytes(bytes),
                        CancellationToken.None
                    )
                    .AsTask()
                    .Bounded();
                await open.Host.ReadAsync(message[0]);
            }
        }
    }

    /// <summary>The first half counts although ten exchanges came after it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Data_counts_over_the_exchanges_and_once(bool toHost)
    {
        await using var open = await OpenLink.CreateAsync(_time);
        var reading = ReadToEndAsync(open);
        await SendHalfAsync();
        for (var i = 0; i < _most; i++)
        {
            await open.Host.RenewAsync();
        }
        await SendHalfAsync();
        await open.Host.RenewAsync();

        await open.Host.SendInitAsync();

        await AssertRefusedAsync(open, reading);

        async Task SendHalfAsync()
        {
            for (var i = 0; i < 20; i++)
            {
                if (toHost)
                {
                    await open.SendAsync(i, _bytesForOne / 40).Bounded();
                    Assert.Equal(i, await open.HostReadAsync());
                }
                else
                {
                    await open.Host.SendAsync(OpenLink.Data(i, _bytesForOne / 40));
                }
            }
        }
    }

    private static async Task AssertRefusedAsync(OpenLink open, Task reading)
    {
        var failure = await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        Assert.Contains("too often", failure.Message);
        open.Link.Close();
        // The refused request gets no answer.
        Assert.Empty(await open.Host.ReadToEndAsync());
    }

    private static async Task ReadToEndAsync(OpenLink open)
    {
        while (true)
        {
            await open.Link.ReadAsync(CancellationToken.None);
        }
    }

    private static void AssertLeft(RekeyPolicy policy, int count, long sent = 0)
    {
        for (var i = 0; i < count; i++)
        {
            policy.HostAsks(sent);
        }
        var e = Assert.Throws<ProtocolException>(() => policy.HostAsks(sent));
        // The owner of the host has to find the setting.
        Assert.Contains("RekeyLimit", e.Message, StringComparison.Ordinal);
    }
}
