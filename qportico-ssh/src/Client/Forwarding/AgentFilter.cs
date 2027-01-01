using System.Buffers.Binary;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// Stands between a host and the user's agent. It reads the host's requests and passes on only a list of the keys,
/// a signature the user has agreed to and the names of the next hosts. It writes each answer itself. Callable from
/// any thread.
/// </summary>
/// <param name="keys">The keys the host may see.</param>
/// <param name="permission">Asks the user.</param>
/// <param name="allowance">Bounds the requests that reach an agent.</param>
/// <param name="isWanted">Whether a program of the user may still use the agent.</param>
internal sealed class AgentFilter(
    ForwardedKeys keys,
    AgentPermission permission,
    HostAllowance allowance,
    Func<bool> isWanted
)
{
    /// <summary>The most bytes of an answer. OpenSSH refuses a longer one.</summary>
    internal const int LongestAnswer = 256 * 1024;

    private const byte _failure = 5;
    private const byte _success = 6;
    private const byte _keys = 12;
    private const byte _signature = 14;

    /// <summary>Answers the requests of one program, one after the other, until it sends no more.</summary>
    /// <exception cref="IOException">The connection to the program has ended.</exception>
    /// <exception cref="ProtocolException">A request has an impossible length.</exception>
    /// <exception cref="OperationCanceledException">It is to end.</exception>
    internal async Task ServeAsync(Stream stream, CancellationToken cancel)
    {
        var route = keys.NewRoute();
        var head = new byte[sizeof(uint)];
        while (
            await stream
                .ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancel)
                .ConfigureAwait(false) == head.Length
        )
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (length is 0 or > AgentRequest.Longest)
            {
                throw new ProtocolException($"A request to the agent has {length} bytes.");
            }
            var message = new byte[length];
            await stream.ReadExactlyAsync(message, cancel).ConfigureAwait(false);
            var answer = await AnswerAsync(message, route, cancel).ConfigureAwait(false);
            await stream.WriteAsync(answer, cancel).ConfigureAwait(false);
            // The channel sends on after a write: its end would drop the answer.
            await stream.FlushAsync(cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Answers one request. A refused host does not learn the reason.</summary>
    private async Task<ReadOnlyMemory<byte>> AnswerAsync(
        ReadOnlyMemory<byte> message,
        ForwardedRoute route,
        CancellationToken cancel
    )
    {
        if (route.IsLost)
        {
            return Refusal();
        }
        var request = AgentRequest.Parse(message);
        // A bind says itself whether it is for a host behind, whose programs then use the channel.
        var isBehind = route.Behind.Count > 0 || request?.Binding is { IsForwarded: true };
        var isPassed =
            request is not null
            && isWanted()
            && allowance.TryTake(isBehind ? allowance.Most / 2 : 0);
        if (AgentRequest.IsBind(message.Span))
        {
            if (isPassed && request!.Binding is { } binding && route.TryAdd(binding))
            {
                return Status(_success);
            }
            route.Lose();
            return Refusal();
        }
        // In a pause no agent is opened for a signature that is refused in any case.
        if (!isPassed || (request!.Key is not null && permission.Rests))
        {
            return Refusal();
        }
        var held = await keys.ListAsync(route, cancel).ConfigureAwait(false);
        if (request.Key is not { } blob)
        {
            return List(held);
        }
        // Only a key that is on the host's own list.
        var key = held.FirstOrDefault(each => each.Key.Offered.Blob.Span.SequenceEqual(blob.Span));
        if (key is null || Algorithm(key.Key, request.Flags) is not { } algorithm)
        {
            return Refusal();
        }
        var use = new SshAgentUse(
            key.Key.Name,
            key.Comment,
            SignedData.Explain(request.Data.Span, blob.Span, route)
        )
        {
            Certificate = key.Key.Certificate,
            Behind = route.Behind,
        };
        return
            await permission.AskAsync(use, cancel).ConfigureAwait(false)
            && isWanted()
            && await keys.SignAsync(key, algorithm, request.Data, route, cancel)
                .ConfigureAwait(false)
                is { } signature
            ? Write(signature.Length, (ref writer) =>
            {
                writer.Byte(_signature);
                writer.String(signature);
            })
            : Refusal();
    }

    /// <summary>
    /// The comments go out cleaned, so that no control character of one reaches the terminal of the host, and the
    /// user reads the same one in the question.
    /// </summary>
    private static ReadOnlyMemory<byte> List(IReadOnlyList<ForwardedKey> held)
    {
        const int perKey = 2 * sizeof(uint);
        var named = held.Select(key =>
            (
                key.Key.Offered.Blob,
                Comment: WireReader.CleanLine(key.Comment, AgentClient.LongestComment)
            )
        );
        var room = LongestAnswer - 1 - sizeof(uint);
        var shown = named
            .TakeWhile(key =>
                (room -= key.Blob.Length + Encoding.UTF8.GetByteCount(key.Comment) + perKey) >= 0
            )
            .ToList();
        return Write(LongestAnswer - room, (ref writer) =>
        {
            writer.Byte(_keys);
            writer.UInt32((uint)shown.Count);
            foreach (var key in shown)
            {
                writer.String(key.Blob.Span);
                writer.Text(key.Comment);
            }
        });
    }

    /// <summary>
    /// The algorithm an agent signs by. Without a flag it is SHA-1 for an RSA key, which nobody gets.
    /// </summary>
    private static string? Algorithm(OutsideKey key, uint flags) =>
        !key.IsRsa ? key.Offered.Type
        : flags == AgentRequest.Sha256 ? "rsa-sha2-256"
        : flags == AgentRequest.Sha512 ? "rsa-sha2-512"
        : null;

    private static ReadOnlyMemory<byte> Refusal() => Status(_failure);

    private static ReadOnlyMemory<byte> Status(byte type) =>
        Write(0, (ref writer) => writer.Byte(type));

    private static ReadOnlyMemory<byte> Write(int length, Writing write)
    {
        // The rest is the lengths, the type and a number.
        var buffer = new byte[length + 16];
        var writer = new WireWriter(buffer.AsSpan(sizeof(uint)));
        write(ref writer);
        BinaryPrimitives.WriteInt32BigEndian(buffer, writer.Length);
        return buffer.AsMemory(0, sizeof(uint) + writer.Length);
    }

    private delegate void Writing(ref WireWriter writer);
}
