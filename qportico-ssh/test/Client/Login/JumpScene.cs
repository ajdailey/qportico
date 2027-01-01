using System.Collections.Concurrent;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>
/// A login over a jump host. The test plays the jump host after its login, and the destination behind it.
/// <see cref="Relay"/> carries the bytes between the two, as a jump host does.
/// </summary>
internal sealed class JumpScene : IAsyncDisposable
{
    /// <summary>No resolver knows it (RFC 6761).</summary>
    internal const string Name = "destination.invalid";

    internal const int Port = 2_022;

    private readonly SemaphoreSlim _turn = new(1);
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private volatile TaskCompletionSource? _gate;
    private Task _relay = Task.CompletedTask;
    private Connection? _connection;

    /// <summary>The login on the jump host; its settings are those of the jump host.</summary>
    internal required LoginScene Way { get; init; }

    /// <summary>What the jump host's login leads to.</summary>
    internal ScriptedHost Destination { get; init; } = new();

    /// <summary>Changes what the jump host passes on to the client.</summary>
    internal Func<byte[], byte[]> Change { get; set; } = data => data;

    internal ScriptedHost Jump => Way.Host;

    /// <summary>The types of the client's messages to the jump host, window grants left out.</summary>
    internal ConcurrentQueue<byte> Seen { get; } = [];

    /// <summary>Ends once the client has closed the channel.</summary>
    internal Task ChannelClosed => _closed.Task;

    /// <summary>Makes the destination's target out of the jump host's.</summary>
    internal static SshTarget Behind(SshTarget jump, params SshCredential[] credentials) =>
        new(Name, "other", Port)
        {
            KnownHosts = [],
            Credentials = credentials,
            Timeout = jump.Timeout,
            KeepAlive = TimeSpan.Zero,
            Route = new SshJump(jump with { KeepAlive = TimeSpan.Zero }),
        };

    /// <summary>Plays the login on the jump host up to its success.</summary>
    internal async Task LogInAsync()
    {
        await Way.StartAsync();
        await Jump.SendAsync([MessageType.LoginSuccess]);
    }

    /// <summary>Reads the request for the channel to the destination, and returns its number and target.</summary>
    internal async Task<(uint Sender, ForwardedConnection Target)> ReadOpenAsync()
    {
        var open = ChannelOpen.Parse(await Jump.ReadAsync(MessageType.ChannelOpen));
        Assert.Equal("direct-tcpip", open.Type);
        return (open.Sender, ForwardedConnection.Parse(open.Data));
    }

    internal Task ConfirmAsync(uint number) =>
        SendAsync(
            (ref writer) =>
                new ChannelOpenConfirmation(number, number, 1 << 30, 1 << 15).Write(ref writer)
        );

    /// <summary>Plays the jump host until the destination is reached, and passes bytes on from then on.</summary>
    internal async Task<uint> ReachAsync()
    {
        await LogInAsync();
        var number = (await ReadOpenAsync()).Sender;
        await ConfirmAsync(number);
        Relay(number);
        return number;
    }

    /// <summary>The same, and plays the destination up to the request that asks for its methods.</summary>
    internal async Task<uint> AskAsync()
    {
        var number = await ReachAsync();
        await Destination.PlayAsync();
        await Destination.ReadAsync(MessageType.LoginRequest);
        return number;
    }

    /// <summary>The same up to the open connection.</summary>
    internal async Task<(Connection Connection, uint Number)> ConnectAsync()
    {
        var number = await AskAsync();
        await Destination.SendAsync([MessageType.LoginSuccess]);
        var login = await Way.Login.Bounded();
        _connection = Connection.Start(login, Way.Target!, Way.Log, Way.Workers.Workers, Way.Time);
        return (_connection, number);
    }

    internal void Relay(uint number) =>
        _relay = Task.WhenAll(ToDestinationAsync(number), ToClientAsync(number));

    /// <summary>
    /// Has the jump host take at most one more message until the result is set, or the scene ends.
    /// </summary>
    internal TaskCompletionSource StopReading()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gate = gate;
        return gate;
    }

    internal async Task SendAsync(Writing message)
    {
        await _turn.WaitAsync();
        try
        {
            await Jump.SendAsync(Wired.Bytes(message));
        }
        finally
        {
            _turn.Release();
        }
    }

    internal Task SendAsync(byte type, uint number) =>
        SendAsync((ref writer) => ChannelSignal.Write(ref writer, type, number));

    internal Task SendDataAsync(uint number, byte[] data) =>
        SendAsync(
            (ref writer) =>
            {
                writer.Byte(MessageType.ChannelData);
                writer.UInt32(number);
                writer.String(data);
            }
        );

    private async Task ToDestinationAsync(uint number)
    {
        try
        {
            while (true)
            {
                await (_gate?.Task ?? Task.CompletedTask);
                var message = await Jump.ReadAnyAsync();
                if (message[0] == MessageType.WindowAdjust)
                {
                    continue;
                }
                Seen.Enqueue(message[0]);
                if (message[0] == MessageType.ChannelData)
                {
                    var data = ChannelData.Parse(message).Data.ToArray();
                    await Destination.Near.WriteAsync(data);
                }
                else if (message[0] == MessageType.ChannelClose)
                {
                    _closed.TrySetResult();
                    await Destination.Near.DisposeAsync();
                    try
                    {
                        await SendAsync(MessageType.ChannelClose, number);
                    }
                    catch (IOException)
                    {
                        // The client has gone. What it has sent before can still be read.
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // One of the three has gone. The test looks at the client.
            await Destination.Near.DisposeAsync();
        }
    }

    private async Task ToClientAsync(uint number)
    {
        var buffer = new byte[Channel.MostData];
        try
        {
            while (await Destination.Near.ReadAsync(buffer) is > 0 and var count)
            {
                await SendDataAsync(number, Change(buffer[..count]));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // As above.
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Each ends a wait of the relay, which uses the ciphers of both hosts until its own end.
        Destination.HangUp();
        Jump.HangUp();
        _gate?.TrySetResult();
        try
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync().AsTask().Bounded();
            }
        }
        finally
        {
            try
            {
                await _relay.Bounded();
            }
            finally
            {
                await Way.DisposeAsync();
                Destination.Dispose();
                _turn.Dispose();
            }
        }
    }
}
