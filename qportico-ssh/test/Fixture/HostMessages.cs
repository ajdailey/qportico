using System.Text;
using Microsoft.DevTunnels.Ssh.IO;
using Microsoft.DevTunnels.Ssh.Messages;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>The request that reports a new screen size, which the server library does not parse.</summary>
internal sealed class WindowChangeMessage : ChannelRequestMessage
{
    internal uint Columns { get; private set; }

    internal uint Rows { get; private set; }

    internal (uint Width, uint Height) Pixels { get; private set; }

    protected override void OnRead(ref SshDataReader reader)
    {
        base.OnRead(ref reader);
        Columns = reader.ReadUInt32();
        Rows = reader.ReadUInt32();
        Pixels = (reader.ReadUInt32(), reader.ReadUInt32());
    }
}

/// <summary>The request for a terminal, with its size in pixels.</summary>
internal sealed class TerminalMessage : ChannelRequestMessage
{
    internal string Term { get; private set; } = "";

    internal uint Columns { get; private set; }

    internal uint Rows { get; private set; }

    internal (uint Width, uint Height) Pixels { get; private set; }

    protected override void OnRead(ref SshDataReader reader)
    {
        base.OnRead(ref reader);
        Term = reader.ReadString(Encoding.UTF8);
        Columns = reader.ReadUInt32();
        Rows = reader.ReadUInt32();
        Pixels = (reader.ReadUInt32(), reader.ReadUInt32());
    }
}

/// <summary>The request that sets a variable, which the server library does not parse.</summary>
internal sealed class VariableMessage : ChannelRequestMessage
{
    internal string Name { get; private set; } = "";

    internal string Value { get; private set; } = "";

    protected override void OnRead(ref SshDataReader reader)
    {
        base.OnRead(ref reader);
        Name = reader.ReadString(Encoding.UTF8);
        Value = reader.ReadString(Encoding.UTF8);
    }
}

/// <summary>
/// Error text. The server library sends none, but its request call sends any message of this base
/// type.
/// </summary>
internal sealed class ErrorTextMessage(string text) : ChannelRequestMessage
{
    private const uint _errorText = 1;

    public override byte MessageType => 95;

    protected override void OnWrite(ref SshDataWriter writer)
    {
        writer.Write(RecipientChannel);
        writer.Write(_errorText);
        writer.Write(text, Encoding.UTF8);
    }
}

/// <summary>A text before the login, sent the same way.</summary>
internal sealed class BannerMessage(string text) : SessionRequestMessage
{
    public override byte MessageType => 53;

    protected override void OnWrite(ref SshDataWriter writer)
    {
        writer.Write(text, Encoding.UTF8);
        writer.Write("", Encoding.ASCII);
    }
}
