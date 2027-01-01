using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Agent;

/// <summary>An agent the test plays, in memory. It answers with the keys it has.</summary>
internal sealed class ScriptedAgent : IAgentEndpoint, IAsyncDisposable
{
    internal const byte Failure = 5;
    internal const byte Success = 6;
    internal const byte ListKeys = 11;
    internal const byte Keys = 12;
    internal const byte SignRequest = 13;
    internal const byte SignResponse = 14;
    internal const byte Extension = 27;

    private readonly ConcurrentQueue<(DuplexStream Near, Task Playing)> _connections = [];
    private readonly (byte[] Blob, TestKey Key)[] _keys;
    private readonly CancellationTokenSource _released = new();

    internal ScriptedAgent(params TestKey[] keys)
        : this([.. keys.Select(key => (key.Blob, key))]) { }

    /// <summary>Lists other public keys than those of its private ones.</summary>
    internal ScriptedAgent(params (byte[] Blob, TestKey Key)[] keys) => _keys = keys;

    public string Name => "mock agent";

    /// <summary>Ends an answer that never comes, so that nothing of the test is left.</summary>
    internal CancellationToken Released => _released.Token;

    /// <summary>Ends when the client has closed every connection it has made by now.</summary>
    internal Task Closed => Task.WhenAll(_connections.Select(each => each.Playing));

    /// <summary>The connections the client has made.</summary>
    internal int Connections => _connections.Count;

    internal void Release() => _released.Cancel();

    /// <summary>What it calls every key.</summary>
    internal byte[] Comment { get; init; } = "comment"u8.ToArray();

    /// <summary>The requests it got, type included.</summary>
    internal ConcurrentQueue<byte[]> Requests { get; } = [];

    /// <summary>
    /// Answers in place of the keys when it returns something. An empty answer hangs up; bytes with
    /// their length in front go out as they are.
    /// </summary>
    internal Func<byte[], Task<byte[]?>> Answer { get; set; } = _ => Task.FromResult<byte[]?>(null);

    public Task<Stream> OpenAsync(CancellationToken cancel)
    {
        var (near, far) = DuplexStream.Create();
        _connections.Enqueue((near, PlayAsync(far)));
        return Task.FromResult<Stream>(near);
    }

    internal static byte[] Message(byte type, params byte[][] parts)
    {
        byte[] body = [type, .. parts.SelectMany(part => part)];
        return [.. Length(body.Length), .. body];
    }

    internal static byte[] Length(int length)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(bytes, length);
        return bytes;
    }

    /// <summary>The flags of each request to sign, and the key it names.</summary>
    internal IReadOnlyList<(byte[] Key, uint Flags)> SignRequests =>
        [
            .. Requests
                .Where(request => request[0] == SignRequest)
                .Select(request =>
                {
                    var reader = new WireReader(request.AsSpan(1));
                    var key = reader.ReadString().ToArray();
                    reader.ReadString();
                    var flags = reader.ReadUInt32();
                    reader.End();
                    return (key, flags);
                }),
        ];

    private async Task PlayAsync(DuplexStream far)
    {
        try
        {
            while (true)
            {
                var length = new byte[sizeof(uint)];
                await far.ReadExactlyAsync(length);
                var request = new byte[BinaryPrimitives.ReadInt32BigEndian(length)];
                await far.ReadExactlyAsync(request);
                Requests.Enqueue(request);
                var answer = await Answer(request) ?? Reply(request);
                if (answer.Length == 0)
                {
                    await far.DisposeAsync();
                    return;
                }
                await far.WriteAsync(answer);
            }
        }
        catch (IOException)
        {
            // The client has closed the connection.
        }
        catch (OperationCanceledException) when (_released.IsCancellationRequested)
        {
            // The answer never came.
        }
    }

    private byte[] Reply(byte[] request)
    {
        switch (request[0])
        {
            case ListKeys:
                return Message(
                    Keys,
                    [Length(_keys.Length), .. _keys.Select(key => Wired.Strings(key.Blob, Comment))]
                );
            case SignRequest:
                var reader = new WireReader(request.AsSpan(1));
                var blob = reader.ReadString().ToArray();
                var data = reader.ReadString().ToArray();
                var name = reader.ReadUInt32() switch
                {
                    2 => "rsa-sha2-256",
                    4 => "rsa-sha2-512",
                    _ => Certificate.PlainName(
                        Encoding.ASCII.GetString(new WireReader(blob).ReadString())
                    ),
                };
                var (_, key) = _keys.First(each => each.Blob.AsSpan().SequenceEqual(blob));
                return Message(SignResponse, Wired.Strings(key.Sign(name, data)));
            default:
                return Message(Failure);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Release();
        foreach (var (near, playing) in _connections)
        {
            await near.DisposeAsync();
            await playing.Bounded();
        }
    }
}
