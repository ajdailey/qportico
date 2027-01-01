namespace QPortico.Core.Ssh;

/// <summary>The hosts of a tunnel's address that are neither a name to look up nor an address.</summary>
public static class SshListen
{
    /// <summary>This computer alone, for a remote tunnel the host alone: <c>127.0.0.1</c> and <c>::1</c>.</summary>
    public const string Local = "localhost";

    /// <summary>Every IPv4 and every IPv6 address.</summary>
    public const string Every = "*";
}
