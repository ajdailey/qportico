using QPortico.Ssh.Client.Channels;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>What a host can make the program hold, and that it comes out as it went in.</summary>
public sealed class ReceiveBufferTests
{
    /// <summary>A window of single bytes, all of one kind or changing with each byte.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Single_bytes_take_no_more_than_the_window(bool alternating)
    {
        const int window = SessionChannel.CommandWindow;
        var buffer = new ReceiveBuffer();

        for (var i = 0; i < window; i++)
        {
            buffer.Add([(byte)i], alternating && i % 2 == 1);
        }

        Assert.InRange(buffer.Capacity, window, window + (3 * ByteQueue.SegmentSize));
        var (output, errors) = ReadAll(buffer);
        Assert.Equal(window, output.Count + errors.Count);
        Assert.Equal(alternating ? window / 2 : 0, errors.Count);
        var step = alternating ? 2 : 1;
        Assert.True(output.Index().All(at => at.Item == (byte)(at.Index * step)));
        Assert.True(errors.Index().All(at => at.Item == (byte)((at.Index * 2) + 1)));
        Assert.InRange(buffer.Capacity, 0, 4 * ByteQueue.SegmentSize);
    }

    /// <summary>Both kinds in the order they came, over many additions and reads of any size.</summary>
    [Fact]
    public void The_order_is_kept()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var random = new SeededRandom(seed);
            var buffer = new ReceiveBuffer();
            var expected = new Queue<(byte Value, bool IsError)>();
            byte value = 0;
            for (var step = 0; step < 400; step++)
            {
                var isError = random.Next(3) == 0;
                var data = Enumerable.Range(0, random.Next(5_000)).Select(_ => value++).ToArray();
                buffer.Add(data, isError);
                Array.ForEach(data, each => expected.Enqueue((each, isError)));

                var target = new byte[1 + random.Next(6_000)];
                var part = buffer.Take(target);
                Assert.Equal(expected.Count == 0, part.Count == 0);
                var isSame = true;
                foreach (var each in target.AsSpan(0, part.Count))
                {
                    isSame &= expected.Dequeue() == (each, part.IsError);
                }
                Assert.True(isSame, $"seed {seed}, step {step}");
            }
        }
    }

    [Fact]
    public void Clearing_empties_it()
    {
        var buffer = new ReceiveBuffer();
        buffer.Add(new byte[100_000], isError: false);

        buffer.Clear();

        Assert.True(buffer.IsEmpty);
        Assert.Equal(0, buffer.Capacity);
        buffer.Add([5], isError: true);
        Assert.Equal((1, true), buffer.Take(new byte[3]));
    }

    private static (List<byte> Output, List<byte> Errors) ReadAll(ReceiveBuffer buffer)
    {
        var (output, errors) = (new List<byte>(), new List<byte>());
        var target = new byte[10_000];
        while (!buffer.IsEmpty)
        {
            var (count, isError) = buffer.Take(target);
            (isError ? errors : output).AddRange(target.AsSpan(0, count));
        }
        return (output, errors);
    }
}
