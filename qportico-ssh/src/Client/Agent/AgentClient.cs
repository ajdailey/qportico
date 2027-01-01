using System.Buffers.Binary;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Agent;

/// <summary>
/// Talks to an SSH agent (RFC 9987), one request at a time. After a failure or a cancel the connection
/// is closed, because an answer could belong to another request.
/// </summary>
internal sealed class AgentClient : IDisposable
{
    /// <summary>The time to connect and list the keys, each.</summary>
    internal static readonly TimeSpan AnswerBound = TimeSpan.FromSeconds(10);

    /// <summary>The time for a signature: the agent can ask the user.</summary>
    internal static readonly TimeSpan SignBound = TimeSpan.FromSeconds(120);

    internal const int MostKeys = 256;

    /// <summary>The most bytes of an answer; it is checked before memory is taken.</summary>
    internal const int LongestMessage = 256 * 1024;

    /// <summary>The most characters of a key's comment.</summary>
    internal const int LongestComment = 256;

    private const byte _failure = 5;
    private const byte _success = 6;
    private const byte _listKeys = 11;
    private const byte _keys = 12;
    private const byte _sign = 13;
    private const byte _signature = 14;
    private const byte _extension = 27;

    private readonly Stream _stream;
    private readonly TimeProvider _time;
    private bool _closed;

    private AgentClient(Stream stream, TimeProvider time) => (_stream, _time) = (stream, time);

    /// <summary>Connects to an agent.</summary>
    /// <exception cref="IOException">There is none, it is not to be trusted, or it is too slow.</exception>
    internal static async Task<AgentClient> OpenAsync(
        IAgentEndpoint endpoint,
        TimeProvider time,
        CancellationToken cancel
    )
    {
        var stream = await WithinAsync(endpoint.OpenAsync, AnswerBound, time, cancel)
            .ConfigureAwait(false);
        return new AgentClient(stream, time);
    }

    /// <summary>
    /// Tells the agent which host the signatures are for, so that a key limited to hosts works. Agents
    /// that do not know the request refuse it.
    /// </summary>
    /// <param name="hostKey">The host's key.</param>
    /// <param name="sessionId">The identifier of the connection.</param>
    /// <param name="signature">The host's signature over it.</param>
    /// <param name="isForwarded">Whether the requests come from a program on that host.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>Whether the agent took it.</returns>
    /// <exception cref="IOException">The agent cannot be used any more.</exception>
    internal Task<bool> BindAsync(
        ReadOnlyMemory<byte> hostKey,
        ReadOnlyMemory<byte> sessionId,
        ReadOnlyMemory<byte> signature,
        bool isForwarded,
        CancellationToken cancel
    )
    {
        var text = "session-bind@openssh.com";
        var request = Write(
            text.Length + hostKey.Length + sessionId.Length + signature.Length,
            (ref writer) =>
            {
                writer.Byte(_extension);
                writer.Text(text);
                writer.String(hostKey.Span);
                writer.String(sessionId.Span);
                writer.String(signature.Span);
                writer.Boolean(isForwarded);
            }
        );
        return AskAsync(request, AnswerBound, answer => answer is [_success], cancel);
    }

    /// <summary>Lists the public keys, as the agent holds them.</summary>
    /// <exception cref="IOException">The agent cannot be used any more.</exception>
    internal Task<IReadOnlyList<ListedKey>> ListAsync(CancellationToken cancel) =>
        AskAsync(Write(0, (ref writer) => writer.Byte(_listKeys)), AnswerBound, ReadKeys, cancel);

    /// <summary>Asks for a signature. The caller verifies it.</summary>
    /// <param name="key">The public key, as the agent listed it.</param>
    /// <param name="algorithm">The signature algorithm.</param>
    /// <param name="data">What to sign.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>The signature, or null when the agent refuses.</returns>
    /// <exception cref="IOException">The agent cannot be used any more.</exception>
    internal Task<byte[]?> SignAsync(
        ReadOnlyMemory<byte> key,
        string algorithm,
        ReadOnlyMemory<byte> data,
        CancellationToken cancel
    )
    {
        var request = Write(key.Length + data.Length, (ref writer) =>
        {
            writer.Byte(_sign);
            writer.String(key.Span);
            writer.String(data.Span);
            // Only RSA has a choice; without a flag it signs over SHA-1.
            writer.UInt32(
                algorithm switch
                {
                    "rsa-sha2-256" => 2,
                    "rsa-sha2-512" => 4,
                    _ => 0,
                }
            );
        });
        return AskAsync(request, SignBound, ReadSignature, cancel);
    }

    private static IReadOnlyList<ListedKey> ReadKeys(ReadOnlySpan<byte> answer)
    {
        var reader = Payload.Open(answer, _keys);
        var count = reader.ReadUInt32();
        if (count > MostKeys)
        {
            throw new ProtocolException($"The agent has {count} keys.");
        }
        var keys = new ListedKey[count];
        for (var i = 0; i < keys.Length; i++)
        {
            var blob = reader.ReadString(LongestMessage).ToArray();
            keys[i] = new ListedKey(
                blob,
                WireReader.Clean(reader.ReadString(LongestMessage), LongestComment)
            );
        }
        reader.End();
        return keys;
    }

    private static byte[]? ReadSignature(ReadOnlySpan<byte> answer)
    {
        if (answer is [_failure, ..])
        {
            return null;
        }
        var reader = Payload.Open(answer, _signature);
        var signature = reader.ReadString(LongestMessage).ToArray();
        reader.End();
        return signature;
    }

    private async Task<T> AskAsync<T>(
        ReadOnlyMemory<byte> request,
        TimeSpan bound,
        Func<ReadOnlySpan<byte>, T> read,
        CancellationToken cancel
    )
    {
        if (_closed)
        {
            throw new IOException("The connection to the agent has ended.");
        }
        try
        {
            var answer = await WithinAsync(
                    stop => ExchangeAsync(request, stop),
                    bound,
                    _time,
                    cancel
                )
                .ConfigureAwait(false);
            return read(answer);
        }
        catch (Exception e)
        {
            Dispose();
            if (e is ProtocolException)
            {
                throw new IOException($"The agent broke a rule: {e.Message}", e);
            }
            throw;
        }
    }

    private async Task<byte[]> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken cancel)
    {
        await _stream.WriteAsync(request, cancel).ConfigureAwait(false);
        await _stream.FlushAsync(cancel).ConfigureAwait(false);
        var head = new byte[sizeof(uint)];
        await _stream.ReadExactlyAsync(head, cancel).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (length is 0 or > LongestMessage)
        {
            throw new ProtocolException($"An answer has {length} bytes.");
        }
        var answer = new byte[length];
        await _stream.ReadExactlyAsync(answer, cancel).ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Runs a step for a limited time. The wait also ends when the step ignores its token; the caller then
    /// closes the connection, which ends the step.
    /// </summary>
    private static async Task<T> WithinAsync<T>(
        Func<CancellationToken, Task<T>> step,
        TimeSpan bound,
        TimeProvider time,
        CancellationToken cancel
    )
    {
        using var limit = new CancellationTokenSource(bound, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancel);
        var working = step(both.Token);
        try
        {
            return await working.WaitAsync(both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e)
        {
#pragma warning disable CA2025 // The tokens the step holds are canceled, so it needs their sources no more.
            _ = DropAsync(working);
#pragma warning restore CA2025
            cancel.ThrowIfCancellationRequested();
            throw new IOException($"No answer in {bound.TotalSeconds} s.", e);
        }
    }

    /// <summary>Closes a connection that comes too late, and takes the failure of the rest.</summary>
    private static async Task DropAsync<T>(Task<T> working)
    {
        await ((Task)working).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (working.IsCompletedSuccessfully)
        {
            (await working.ConfigureAwait(false) as IDisposable)?.Dispose();
        }
    }

    /// <param name="length">The bytes of the values in the message.</param>
    /// <param name="write">Writes it.</param>
    private static ReadOnlyMemory<byte> Write(int length, Writing write)
    {
        // The rest is the numbers and the length of each value.
        var buffer = new byte[length + 64];
        var writer = new WireWriter(buffer.AsSpan(sizeof(uint)));
        write(ref writer);
        BinaryPrimitives.WriteInt32BigEndian(buffer, writer.Length);
        return buffer.AsMemory(0, sizeof(uint) + writer.Length);
    }

    private delegate void Writing(ref WireWriter writer);

    public void Dispose()
    {
        _closed = true;
        _stream.Dispose();
    }
}

/// <summary>A public key of an agent.</summary>
/// <param name="Blob">The key or certificate, as the agent holds it.</param>
/// <param name="Comment">The agent's name for it, cleaned; can be empty.</param>
internal readonly record struct ListedKey(ReadOnlyMemory<byte> Blob, string Comment);
