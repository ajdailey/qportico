using QPortico.App.Session;

namespace QPortico.App.Tests.Session;

public sealed class OutgoingDataTests
{
    [Fact]
    public async Task Answers_beyond_the_bound_are_dropped_and_input_is_not()
    {
        var data = new OutgoingData();
        Assert.True(data.Reply(new byte[OutgoingData.ReplyBytes]));
        Assert.False(data.Reply(new byte[1]));
        data.Send(new byte[10 * OutgoingData.ReplyBytes]);
        data.Close();
        var sent = new List<int>();

        await data.DrainAsync(
            (bytes, _) =>
            {
                sent.Add(bytes.Length);
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal([OutgoingData.ReplyBytes, 10 * OutgoingData.ReplyBytes], sent);
    }

    [Fact]
    public async Task Sent_answers_make_room_for_new_ones()
    {
        var data = new OutgoingData();
        var sent = 0;
        data.Reply(new byte[OutgoingData.ReplyBytes]);
        data.Send(new byte[1]);

        await data.DrainAsync(
            (_, _) =>
            {
                // The write of the input comes after the answer has left.
                if (++sent == 2)
                {
                    Assert.True(data.Reply(new byte[OutgoingData.ReplyBytes]));
                    data.Close();
                }
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(3, sent);
    }
}
