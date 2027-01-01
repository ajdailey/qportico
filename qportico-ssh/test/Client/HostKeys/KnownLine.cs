using QPortico.Ssh.Client.HostKeys;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>Reads one line without a file.</summary>
internal static class KnownLine
{
    internal static KnownHostsLine? Read(ReadOnlySpan<byte> line, KnownHostsName name)
    {
        var steps = 0L;
        return KnownHostsLine.Read(line, name, ref steps, out _, out _);
    }
}
