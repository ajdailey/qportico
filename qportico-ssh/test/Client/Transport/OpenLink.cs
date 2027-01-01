using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>A connection to a <see cref="ScriptedHost"/> on which the login has ended.</summary>
internal sealed class OpenLink : IAsyncDisposable
{
    internal const string Older = "aes256-ctr";

    private readonly Attempt _attempt;

    private OpenLink(ScriptedHost host, Attempt attempt)
    {
        Host = host;
        _attempt = attempt;
    }

    internal ScriptedHost Host { get; }

    internal MessageLink Link => _attempt.Link;

    /// <summary>What the first key exchange agreed on.</summary>
    internal ExchangeResult Exchange { get; private set; } = null!;

    /// <summary>Connects.</summary>
    /// <param name="time">Its clock.</param>
    /// <param name="policy">When new keys are due.</param>
    /// <param name="strict">Whether the host knows the strict key exchange.</param>
    /// <param name="cipher">The cipher in both directions.</param>
    /// <param name="room">See <see cref="DuplexStream.Create"/>.</param>
    /// <param name="log">Receives the client's lines.</param>
    /// <param name="wrap">Puts a stream of the test around the client's end.</param>
    internal static async Task<OpenLink> CreateAsync(
        TimeProvider? time = null,
        RekeyPolicy? policy = null,
        bool strict = true,
        string cipher = Older,
        int room = int.MaxValue,
        TestLog? log = null,
        Func<Stream, Stream>? wrap = null
    )
    {
        var host = CreateHost(strict, cipher, room);
        var open = new OpenLink(
            host,
            new Attempt(wrap?.Invoke(host.Near) ?? host.Near)
            {
                Time = time ?? TimeProvider.System,
                Policy = policy,
                Log = log ?? new TestLog(),
            }
        );
        try
        {
            var playing = host.PlayAsync();
            open.Exchange = await open._attempt.ExchangeAsync().Beside(playing);
            await open._attempt.RequestServiceAsync().Beside(playing);
            await playing.Bounded();
            open.Link.LoggedIn();
            host.LoggedIn();
            return open;
        }
        catch
        {
            await open.DisposeAsync();
            throw;
        }
    }

    internal static ScriptedHost CreateHost(
        bool strict = true,
        string cipher = Older,
        int room = int.MaxValue
    )
    {
        var host = new ScriptedHost(room: room) { Strict = strict };
        host.Init = host.Init with
        {
            KeyExchanges = strict ? host.Init.KeyExchanges : [host.KeyExchange],
            CiphersToHost = [cipher],
            CiphersToClient = [cipher],
        };
        return host;
    }

    /// <summary>Data for a channel whose number says which message it is.</summary>
    internal static byte[] Data(int number, int size = 0)
    {
        var data = new byte[size];
        return Wired.Bytes(
            (ref writer) =>
                new ChannelData { Recipient = (uint)number, Data = data }.Write(ref writer)
        );
    }

    /// <summary>The client sends <see cref="Data"/>.</summary>
    internal Task SendAsync(int number, int size = 0) =>
        SendWithAsync(number, CancellationToken.None, size);

    internal Task SendWithAsync(int number, CancellationToken cancel, int size = 0) =>
        NoteAsync(
            Link.SendAsync(
                    Data(number, size),
                    static (ref writer, message) => writer.Bytes(message),
                    cancel
                )
                .AsTask()
        );

    /// <summary>The client reads <see cref="Data"/>.</summary>
    internal async Task<int> ReadAsync()
    {
        var number = -1;
        await NoteAsync(ReadNumberAsync());
        return number;

        async Task ReadNumberAsync() =>
            number = Number(await Link.ReadAsync(CancellationToken.None));
    }

    /// <summary>Keeps a flow's failure for a host that waits in vain.</summary>
    private async Task NoteAsync(Task flow)
    {
        try
        {
            await flow;
        }
        catch (Exception e)
        {
            Host.ClientFailure ??= e;
            throw;
        }
    }

    /// <summary>The host reads <see cref="Data"/>.</summary>
    internal async Task<int> HostReadAsync() =>
        Number(await Host.ReadAsync(MessageType.ChannelData));

    internal static int Number(ReadOnlyMemory<byte> message)
    {
        Assert.Equal(MessageType.ChannelData, message.Span[0]);
        return (int)ChannelData.Parse(message.Span).Recipient;
    }

    public async ValueTask DisposeAsync()
    {
        await _attempt.DisposeAsync();
        Host.Dispose();
    }
}
