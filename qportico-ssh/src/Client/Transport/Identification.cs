using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>The version lines without their ends; both enter the exchange hash.</summary>
internal sealed record Versions(ReadOnlyMemory<byte> Client, ReadOnlyMemory<byte> Host);

/// <summary>Exchanges the version lines (RFC 4253 Sec 4.2).</summary>
internal static class Identification
{
    /// <summary>The lines a host can send before its version; they go to the log.</summary>
    internal const int MostLines = 64;

    /// <summary>The bytes of all lines.</summary>
    internal const int MostBytes = 32 * 1024;

    /// <summary>The version line with its end.</summary>
    internal const int LongestVersion = 255;

    /// <summary>Our line. A minus sign in the program's version would start another field.</summary>
    internal static ReadOnlyMemory<byte> Ours { get; } =
        Encoding.ASCII.GetBytes(
            $"SSH-2.0-QPortico_{typeof(Identification).Assembly.GetName().Version?.ToString(3)}"
        );

    /// <summary>Sends our line and reads the host's. Nothing after it is taken from the stream.</summary>
    /// <exception cref="SshException">The host does not speak SSH 2.</exception>
    /// <exception cref="ProtocolException">It breaks a rule.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal static async Task<Versions> ExchangeAsync(
        Stream stream,
        IClientLog log,
        CancellationToken cancel
    )
    {
        byte[] ours = [.. Ours.Span, .. "\r\n"u8];
        await stream.WriteAsync(ours, cancel).ConfigureAwait(false);
        await stream.FlushAsync(cancel).ConfigureAwait(false);
        var text = new byte[MostBytes];
        var end = 0;
        for (var lines = 0; lines <= MostLines; lines++)
        {
            var start = end;
            end = await ReadLineAsync(stream, text, start, cancel).ConfigureAwait(false);
            var line = text.AsMemory(start, end - start - 1);
            if (line.Span.EndsWith("\r"u8))
            {
                line = line[..^1];
            }
            if (line.Span.StartsWith("SSH-"u8))
            {
                Check(line.Span);
                return new Versions(Ours, line);
            }
            log.Information($"The host says before its version: {Clean(line.Span)}");
        }
        throw new ProtocolException($"The host sent over {MostLines} lines before its version.");
    }

    /// <summary>
    /// Reads one line behind the earlier ones, byte by byte: what follows belongs to the first
    /// packet, and a stream takes nothing back.
    /// </summary>
    /// <returns>Where the line ends, its line feed included.</returns>
    private static async Task<int> ReadLineAsync(
        Stream stream,
        byte[] text,
        int start,
        CancellationToken cancel
    )
    {
        for (var end = start; end < text.Length; )
        {
            if (await stream.ReadAsync(text.AsMemory(end, 1), cancel).ConfigureAwait(false) == 0)
            {
                throw new EndOfStreamException("The host closed the connection without a version.");
            }
            var value = text[end++];
            if (value == '\n')
            {
                return end;
            }
            if (value == 0)
            {
                throw new ProtocolException("A line before the first packet has a zero byte.");
            }
            if (end - start == LongestVersion && text.AsSpan(start).StartsWith("SSH-"u8))
            {
                throw new ProtocolException("The host's version line is too long.");
            }
        }
        throw new ProtocolException("The host sent too much text before its version.");
    }

    private static void Check(ReadOnlySpan<byte> version)
    {
        // A host that speaks both versions calls itself 1.99 (RFC 4253 Sec 5.1).
        if (version.StartsWith("SSH-2.0-"u8) || version.StartsWith("SSH-1.99-"u8))
        {
            return;
        }
        throw new SshException(
            SshFailure.UnsupportedVersion,
            version.StartsWith("SSH-1."u8)
                ? "The host speaks SSH 1 only."
                : "The host's version is not known."
        )
        {
            HostVersion = Clean(version),
        };
    }

    private static string Clean(ReadOnlySpan<byte> line) =>
        WireReader.CleanLine(WireReader.Clean(line, WireLimits.Text), WireLimits.Text);
}
