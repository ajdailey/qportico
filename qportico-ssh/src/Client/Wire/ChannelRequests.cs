using System.Net;
using QPortico.Core.Terminal;

namespace QPortico.Ssh.Client.Wire;

/// <summary>A request about one channel (RFC 4254 Sec 5.4).</summary>
internal readonly ref struct ChannelRequest
{
    internal required uint Recipient { get; init; }

    internal required string Type { get; init; }

    internal required bool WantReply { get; init; }

    /// <summary>What follows; its form depends on the type.</summary>
    internal ReadOnlySpan<byte> Data { get; init; }

    internal static ChannelRequest Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.ChannelRequest);
        return new ChannelRequest
        {
            Recipient = reader.ReadUInt32(),
            Type = reader.ReadName(),
            WantReply = reader.ReadBoolean(),
            Data = reader.ReadRest(),
        };
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Byte(MessageType.ChannelRequest);
        writer.UInt32(Recipient);
        writer.Text(Type);
        writer.Boolean(WantReply);
        writer.Bytes(Data);
    }
}

/// <summary>How a program ended (RFC 4254 Sec 6.10).</summary>
/// <param name="Status">Its exit status; null when a signal ended it.</param>
/// <param name="Signal">The signal, without "SIG"; null when it ended on its own. Cleaned.</param>
internal sealed record ProgramExit(uint? Status, string? Signal)
{
    internal const string StatusType = "exit-status";
    internal const string SignalType = "exit-signal";

    /// <summary>Reads the data of an <c>exit-status</c> request.</summary>
    internal static ProgramExit ParseStatus(ReadOnlySpan<byte> data)
    {
        var reader = new WireReader(data);
        var status = reader.ReadUInt32();
        reader.End();
        return new ProgramExit(status, null);
    }

    /// <summary>Reads the data of an <c>exit-signal</c> request.</summary>
    internal static ProgramExit ParseSignal(ReadOnlySpan<byte> data)
    {
        var reader = new WireReader(data);
        var signal = WireReader.CleanLine(reader.ReadText(), WireLimits.Name);
        reader.ReadBoolean(); // Whether it left a core file.
        reader.ReadString(); // An error message.
        reader.SkipLanguage();
        reader.End();
        return new ProgramExit(null, signal);
    }
}

/// <summary>
/// The end points of a forwarded connection (RFC 4254 Sec 7.2): the data of a
/// <c>forwarded-tcpip</c> or a <c>direct-tcpip</c> channel.
/// </summary>
/// <param name="Host">Where it was connected, or is to be. Cleaned when it comes from the host.</param>
/// <param name="Port">The port there.</param>
/// <param name="Origin">The address it comes from.</param>
/// <param name="OriginPort">The port it comes from.</param>
internal sealed record ForwardedConnection(string Host, int Port, string Origin, int OriginPort)
{
    internal static ForwardedConnection Parse(ReadOnlySpan<byte> data)
    {
        var reader = new WireReader(data);
        var message = new ForwardedConnection(
            WireReader.CleanLine(reader.ReadText(), WireLimits.Text),
            ReadPort(ref reader),
            WireReader.CleanLine(reader.ReadText(), WireLimits.Text),
            ReadPort(ref reader)
        );
        reader.End();
        return message;
    }

    /// <summary>Writes the data of a request to listen, or to stop (RFC 4254 Sec 7.1).</summary>
    internal static void WriteAddress(ref WireWriter writer, string address, int port)
    {
        writer.Text(address);
        writer.UInt32((uint)port);
    }

    /// <summary>Reads the port the host chose for a tunnel (RFC 4254 Sec 7.1).</summary>
    internal static int ParseBoundPort(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.RequestSuccess);
        var port = ReadPort(ref reader);
        reader.End();
        return port;
    }

    internal void Write(ref WireWriter writer)
    {
        writer.Text(Host);
        writer.UInt32((uint)Port);
        writer.Text(Origin);
        writer.UInt32((uint)OriginPort);
    }

    private static int ReadPort(ref WireReader reader)
    {
        var port = reader.ReadUInt32();
        return port <= IPEndPoint.MaxPort
            ? (int)port
            : throw new ProtocolException($"{port} is not a port.");
    }
}

/// <summary>Writes the data of our own channel requests (RFC 4254 Sec 6).</summary>
internal static class SessionRequests
{
    private const byte _utf8Input = 42;
    private const byte _endOfModes = 0;

    /// <summary>Writes the data of <c>pty-req</c>: the only mode is <c>IUTF8</c> (RFC 8160).</summary>
    internal static void WriteTerminal(
        ref WireWriter writer,
        string terminal,
        TerminalSize size,
        CellPixels cell
    )
    {
        writer.Text(terminal);
        WriteSize(ref writer, size, cell);
        writer.String([_utf8Input, 0, 0, 0, 1, _endOfModes]);
    }

    /// <summary>
    /// Writes the data of <c>window-change</c>: cells, then pixels, which are 0 by 0 when the cell is not
    /// known.
    /// </summary>
    internal static void WriteSize(ref WireWriter writer, TerminalSize size, CellPixels cell)
    {
        var pixels = cell.Of(size);
        writer.UInt32((uint)size.Columns);
        writer.UInt32((uint)size.Rows);
        writer.UInt32((uint)pixels.Width);
        writer.UInt32((uint)pixels.Height);
    }

    /// <summary>Writes the data of <c>env</c>.</summary>
    internal static void WriteVariable(ref WireWriter writer, string name, string value)
    {
        writer.Text(name);
        writer.Text(value);
    }

    /// <summary>
    /// Writes the data of <c>exec</c> or <c>subsystem</c>: the command, or the subsystem's name.
    /// </summary>
    internal static void WriteCommand(ref WireWriter writer, string command) =>
        writer.Text(command);
}
