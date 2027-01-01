using System.Buffers.Binary;
using System.Net;
using System.Text;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// The server side of SOCKS version 5 (RFC 1928), 4 and 4a: connections only, without a login. The
/// host resolves the names. It reads no byte past the request, because the client's data can
/// follow at once.
/// </summary>
internal static class Socks
{
    private const byte _connect = 1;

    /// <summary>The longest name and user name a client of version 4 can send.</summary>
    internal const int LongestText = 255;

    /// <summary>What a client asks for, and the answers its version understands.</summary>
    private sealed record Request(string Host, int Port, byte[] Done, byte[] Refused);

    /// <summary>Reads a request, connects and answers it.</summary>
    /// <param name="near">The client.</param>
    /// <param name="connect">Connects to a host and port.</param>
    /// <param name="limit">The time for the whole request; connecting does not count.</param>
    /// <param name="time">Measures it.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>The connection, or null when the client was refused.</returns>
    /// <exception cref="IOException">
    /// The client does not speak SOCKS, has gone or took too long.
    /// </exception>
    internal static async Task<Link?> ServeAsync(
        Stream near,
        Func<string, int, CancellationToken, Task<Link>> connect,
        TimeSpan limit,
        TimeProvider time,
        CancellationToken cancel
    )
    {
        var request = await ReadRequestAsync(near, limit, time, cancel).ConfigureAwait(false);
        if (request is null)
        {
            return null;
        }

        Link far;
        try
        {
            far = await connect(request.Host, request.Port, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SshException or TunnelBlockedException or ArgumentException)
        {
            await near.WriteAsync(request.Refused, cancel).ConfigureAwait(false);
            throw;
        }
        try
        {
            await near.WriteAsync(request.Done, cancel).ConfigureAwait(false);
            return far;
        }
        catch
        {
            far.Dispose();
            throw;
        }
    }

    /// <summary>Reads a request; null when the client was refused.</summary>
    private static async Task<Request?> ReadRequestAsync(
        Stream near,
        TimeSpan limit,
        TimeProvider time,
        CancellationToken cancel
    )
    {
        using var expired = new CancellationTokenSource(limit, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(expired.Token, cancel);
        try
        {
            var version = await ReadByteAsync(near, either.Token).ConfigureAwait(false);
            return version switch
            {
                4 => await ReadVersion4Async(near, either.Token).ConfigureAwait(false),
                5 => await ReadVersion5Async(near, either.Token).ConfigureAwait(false),
                _ => throw new IOException($"The client speaks SOCKS {version}, not 4 or 5."),
            };
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException(
                $"The client sent no whole request within {limit.TotalSeconds} s."
            );
        }
    }

    /// <summary>
    /// The command, the port, an IPv4 address and a user name that ends with a zero. An address of
    /// 0.0.0.1 to 0.0.0.255 means version 4a: the host's name follows, and ends with a zero.
    /// </summary>
    private static async Task<Request?> ReadVersion4Async(Stream near, CancellationToken cancel)
    {
        byte[] done = [0, 90, 0, 0, 0, 0, 0, 0];
        byte[] refused = [0, 91, 0, 0, 0, 0, 0, 0];

        var head = await ReadAsync(near, 7, cancel).ConfigureAwait(false);
        var user = await ReadTextAsync(near, cancel).ConfigureAwait(false);
        var address = head[3..];
        var host =
            address is [0, 0, 0, not 0] && user is not null
                ? await ReadTextAsync(near, cancel).ConfigureAwait(false)
                : new IPAddress(address).ToString();
        if (head[0] != _connect || user is null || string.IsNullOrEmpty(host))
        {
            await near.WriteAsync(refused, cancel).ConfigureAwait(false);
            return null;
        }
        return new Request(
            host,
            BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(1)),
            done,
            refused
        );
    }

    private static async Task<Request?> ReadVersion5Async(Stream near, CancellationToken cancel)
    {
        const byte noLogin = 0;
        const byte noneAcceptable = 0xFF;

        var count = await ReadByteAsync(near, cancel).ConfigureAwait(false);
        var methods = await ReadAsync(near, count, cancel).ConfigureAwait(false);
        var method = methods.Contains(noLogin) ? noLogin : noneAcceptable;
        await near.WriteAsync(new byte[] { 5, method }, cancel).ConfigureAwait(false);
        if (method != noLogin)
        {
            return null;
        }

        var head = await ReadAsync(near, 4, cancel).ConfigureAwait(false);
        if (head[0] != 5)
        {
            throw new IOException($"The client changed to SOCKS {head[0]}.");
        }
        var length = head[3] switch
        {
            1 => 4,
            3 => await ReadByteAsync(near, cancel).ConfigureAwait(false),
            4 => 16,
            _ => -1,
        };
        if (length < 0)
        {
            await near.WriteAsync(Answer(8), cancel).ConfigureAwait(false);
            return null;
        }
        var address = await ReadAsync(near, length, cancel).ConfigureAwait(false);
        var host = head[3] == 3 ? Encoding.UTF8.GetString(address) : $"{new IPAddress(address)}";
        var port = BinaryPrimitives.ReadUInt16BigEndian(
            await ReadAsync(near, 2, cancel).ConfigureAwait(false)
        );
        if (head[1] != _connect)
        {
            await near.WriteAsync(Answer(7), cancel).ConfigureAwait(false);
            return null;
        }
        return new Request(host, port, Answer(0), Answer(5));

        // Without the address the host connected from, which it does not tell.
        static byte[] Answer(byte code) => [5, code, 0, 1, 0, 0, 0, 0, 0, 0];
    }

    /// <summary>Reads up to a zero; null when none comes in time.</summary>
    private static async Task<string?> ReadTextAsync(Stream near, CancellationToken cancel)
    {
        var text = new byte[LongestText];
        for (var length = 0; ; length++)
        {
            var next = await ReadByteAsync(near, cancel).ConfigureAwait(false);
            if (next == 0)
            {
                return Encoding.UTF8.GetString(text, 0, length);
            }
            if (length == LongestText)
            {
                return null;
            }
            text[length] = next;
        }
    }

    private static async Task<byte> ReadByteAsync(Stream near, CancellationToken cancel) =>
        (await ReadAsync(near, 1, cancel).ConfigureAwait(false))[0];

    private static async Task<byte[]> ReadAsync(Stream near, int count, CancellationToken cancel)
    {
        var data = new byte[count];
        await near.ReadExactlyAsync(data, cancel).ConfigureAwait(false);
        return data;
    }
}
