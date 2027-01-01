using System.Text;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>
/// Sends requests to a proxy and reads its answers. It takes no byte past an answer: the host's first ones can
/// follow at once.
/// </summary>
/// <param name="stream">The connection to the proxy.</param>
/// <param name="cancel">Ends the attempt.</param>
internal sealed class ProxyStream(Stream stream, CancellationToken cancel)
{
    /// <summary>The most bytes of a line.</summary>
    internal const int LongestLine = 8 * 1024;

    /// <summary>The most bytes of all lines.</summary>
    internal const int MostBytes = 32 * 1024;

    private int _bytes;

    /// <summary>
    /// Sends a request. A proxy can refuse and close before it has read one, so a failure shows only when there
    /// is no answer either.
    /// </summary>
    internal async Task SendAsync(ReadOnlyMemory<byte> request)
    {
        try
        {
            await stream.WriteAsync(request, cancel).ConfigureAwait(false);
            await stream.FlushAsync(cancel).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The read that follows gives the answer, or fails itself.
        }
    }

    /// <summary>Reads exactly a number of bytes.</summary>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<byte[]> ReadAsync(int count)
    {
        var bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>Reads one line, byte by byte.</summary>
    /// <returns>The line without its end, one character for each byte.</returns>
    /// <exception cref="ProtocolException">It is too long, or no line of HTTP.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<string> ReadLineAsync()
    {
        var line = new byte[LongestLine];
        var one = new byte[1];
        for (var length = 0; ; )
        {
            await stream.ReadExactlyAsync(one, cancel).ConfigureAwait(false);
            if (++_bytes > MostBytes)
            {
                throw new ProtocolException("The proxy's answer is too long.");
            }
            if (one[0] == '\n')
            {
                var text = line.AsSpan(0, length);
                return Encoding.Latin1.GetString(text.EndsWith("\r"u8) ? text[..^1] : text);
            }
            if (one[0] == 0 || (length > 0 && line[length - 1] == '\r'))
            {
                throw new ProtocolException("The proxy's answer has a zero byte or a lone CR.");
            }
            if (length == line.Length)
            {
                throw new ProtocolException("A line of the proxy's answer is too long.");
            }
            line[length++] = one[0];
        }
    }
}
