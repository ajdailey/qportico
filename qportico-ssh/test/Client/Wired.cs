using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client;

/// <summary>Writes into a writer.</summary>
internal delegate void Writing(ref WireWriter writer);

/// <summary>Builds bytes in the SSH encoding.</summary>
internal static class Wired
{
    internal static byte[] Bytes(Writing write)
    {
        var buffer = new byte[WireLimits.Packet * 4];
        var writer = new WireWriter(buffer);
        write(ref writer);
        return buffer[..writer.Length];
    }

    /// <summary>Strings after one another.</summary>
    internal static byte[] Strings(params byte[][] values) =>
        Bytes(
            (ref writer) =>
            {
                foreach (var value in values)
                {
                    writer.String(value);
                }
            }
        );

    internal static byte[] Number(ReadOnlySpan<byte> value)
    {
        var buffer = new byte[value.Length + 5];
        var writer = new WireWriter(buffer);
        writer.Number(value);
        return buffer[..writer.Length];
    }
}
