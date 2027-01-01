using System.Text;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>Requests that arrive in pieces, never end or are damaged.</summary>
public sealed class SocksTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(40);

    /// <summary>What the client sends after its request; the proxy must leave it for the host.</summary>
    private static readonly byte[] _data = "data"u8.ToArray();

    /// <summary>A request, the target it names and the whole answer.</summary>
    public static TheoryData<string, string, string> Requests =>
        new()
        {
            { "04 01 00 50 7F 00 00 01 6D 65 00", "127.0.0.1:80", "00 5A 00 00 00 00 00 00" },
            { "04 01 00 50 00 00 00 00 00", "0.0.0.0:80", "00 5A 00 00 00 00 00 00" },
            {
                "04 01 01 BB 00 00 00 07 6D 65 00 61 2E 62 00",
                "a.b:443",
                "00 5A 00 00 00 00 00 00"
            },
            { "05 01 00 05 01 00 01 7F 00 00 01 00 50", "127.0.0.1:80", _done },
            { "05 02 02 00 05 01 00 03 03 61 2E 62 01 BB", "a.b:443", _done },
            {
                "05 01 00 05 01 00 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 01 00 50",
                "::1:80",
                _done
            },
        };

    private const string _done = "05 00 05 00 00 01 00 00 00 00 00 00";

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task A_request_works_split_at_any_byte(
        string request,
        string target,
        string answer
    )
    {
        var bytes = Bytes(request);
        for (var split = 0; split <= bytes.Length; split++)
        {
            Assert.Equal((target, answer), await ServeAsync(bytes, [split]));
        }
        Assert.Equal(
            (target, answer),
            await ServeAsync(bytes, [.. Enumerable.Range(0, bytes.Length)])
        );
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task A_request_that_ends_early_connects_nowhere(
        string request,
        string target,
        string answer
    )
    {
        Assert.NotEmpty(target + answer);
        var bytes = Bytes(request);
        for (var length = 0; length < bytes.Length; length++)
        {
            using var client = new Client(bytes[..length], []);
            await Assert.ThrowsAsync<EndOfStreamException>(() =>
                Socks.ServeAsync(
                    client,
                    NotCalled,
                    _limit,
                    TimeProvider.System,
                    CancellationToken.None
                )
            );
        }
    }

    [Theory]
    [InlineData("04 01 00 50 7F 00 00 01")]
    [InlineData("04 01 00 50 00 00 00 01 00")]
    public async Task A_text_without_an_end_is_refused(string start)
    {
        using var client = new Client(Bytes(start), []) { Endless = true };

        Assert.Null(
            await Socks.ServeAsync(
                client,
                NotCalled,
                _limit,
                TimeProvider.System,
                CancellationToken.None
            )
        );

        Assert.Equal("00 5B 00 00 00 00 00 00", client.Answer);
        Assert.Equal(Bytes(start).Length + Socks.LongestText + 1, client.Position);
    }

    [Theory]
    [InlineData("")]
    [InlineData("05 01 00 05 01")]
    [InlineData("04 01 00 50 7F 00 00 01 6D")]
    public async Task A_client_that_stops_within_its_request_is_dropped(string start)
    {
        var time = new ManualTime();
        using var client = new Client(Bytes(start), []) { Silent = true };
#pragma warning disable CA2025 // Awaited below; a client closed early only ends it.
        var serving = Socks.ServeAsync(client, NotCalled, _limit, time, CancellationToken.None);
#pragma warning restore CA2025
        time.Advance(_limit - TimeSpan.FromSeconds(1));
        Assert.False(serving.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<IOException>(() => serving.Bounded());
        Assert.Contains("within 40 s", e.Message, StringComparison.Ordinal);
    }

    /// <summary>The host can take long to reach the target, which is not the client's fault.</summary>
    [Fact]
    public async Task Connecting_does_not_count_as_the_request()
    {
        var time = new ManualTime();
        using var client = new Client(Bytes("04 01 00 50 7F 00 00 01 00"), []);

        using var link = await Socks.ServeAsync(
            client,
            (_, _, cancel) =>
            {
                time.Advance(2 * _limit);
                cancel.ThrowIfCancellationRequested();
                return Task.FromResult<Link>(new NoLink());
            },
            _limit,
            time,
            CancellationToken.None
        );

        Assert.NotNull(link);
    }

    [Fact]
    public async Task The_longest_name_is_accepted()
    {
        var name = new string('n', Socks.LongestText);
        byte[] request =
        [
            .. Bytes("04 01 00 50 00 00 00 01 00"),
            .. Encoding.ASCII.GetBytes(name),
            0,
        ];

        Assert.Equal((name + ":80", "00 5A 00 00 00 00 00 00"), await ServeAsync(request, []));
    }

    /// <summary>Returns the target and the answer, and checks that the data after the request is left.</summary>
    private static async Task<(string Target, string Answer)> ServeAsync(
        byte[] request,
        int[] splits
    )
    {
        using var client = new Client([.. request, .. _data], splits);
        var target = "";
        using var link = await Socks.ServeAsync(
            client,
            (host, port, _) =>
            {
                target = $"{host}:{port}";
                return Task.FromResult<Link>(new NoLink());
            },
            _limit,
            TimeProvider.System,
            CancellationToken.None
        );
        Assert.NotNull(link);
        Assert.Equal(request.Length, client.Position);
        return (target, client.Answer);
    }

    private static Task<Link> NotCalled(string host, int port, CancellationToken cancel) =>
        throw new InvalidOperationException("It must not connect.");

    private static byte[] Bytes(string text) => Convert.FromHexString(text.Replace(" ", ""));

    private sealed class NoLink() : Link(Stream.Null)
    {
        internal override void EndWriting() { }
    }

    /// <summary>A client whose data arrives in pieces.</summary>
    /// <param name="data">What it sends.</param>
    /// <param name="splits">Where one piece ends and the next starts.</param>
    private sealed class Client(byte[] data, int[] splits) : MemoryStream
    {
        private readonly MemoryStream _answer = new();
        private int _position;

        /// <summary>Goes on with the letter x after the data.</summary>
        internal bool Endless { get; init; }

        /// <summary>Sends nothing after the data, and stays.</summary>
        internal bool Silent { get; init; }

        /// <summary>The number of bytes read.</summary>
        public override long Position => _position;

        internal string Answer =>
            Convert
                .ToHexString(_answer.ToArray())
                .Chunk(2)
                .Aggregate("", (text, pair) =>
                    text + (text.Length > 0 ? " " : "") + new string(pair)
                );

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (_position == data.Length && Silent)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            if (_position >= data.Length && Endless)
            {
                buffer.Span.Fill((byte)'x');
                _position += buffer.Length;
                return buffer.Length;
            }
            var end = splits.Where(split => split > _position).Append(data.Length).Min();
            var count = Math.Min(buffer.Length, end - _position);
            data.AsSpan(_position, count).CopyTo(buffer.Span);
            _position += count;
            return count;
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => _answer.WriteAsync(buffer, cancellationToken);
    }
}
