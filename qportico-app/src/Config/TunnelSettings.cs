using QPortico.Core.Ssh;

namespace QPortico.App.Config;

/// <summary>The limits of a tunnel.</summary>
/// <param name="Connections"><c>tunnel.connections</c>: the most connections at a time.</param>
/// <param name="SocksSeconds"><c>tunnel.socks.seconds</c>: the time for a SOCKS request.</param>
public sealed record TunnelSettings(
    int Connections = TunnelSettings.DefaultConnections,
    int SocksSeconds = TunnelSettings.DefaultSocksSeconds
)
{
    /// <summary>As many connections as a browser opens in all.</summary>
    public const int DefaultConnections = 256;

    /// <summary>A browser opens six to one host, so fewer would stall a single page.</summary>
    public const int FewestConnections = 8;

    /// <summary>At 2 MB of buffer each, a full tunnel takes up to 2 GB.</summary>
    public const int MostConnections = 1024;

    /// <summary>Room for a slow network.</summary>
    public const int DefaultSocksSeconds = 30;

    /// <summary>Time for two lost packets, which TCP sends again after 1 s and 2 s more.</summary>
    public const int FewestSocksSeconds = 5;

    /// <summary>A silent client holds its place for five minutes at most.</summary>
    public const int MostSocksSeconds = 300;

    /// <summary>Returns these settings with what the user changed.</summary>
    /// <param name="before">What the user saw.</param>
    /// <param name="after">What the user chose.</param>
    public TunnelSettings Changed(TunnelSettings before, TunnelSettings after) =>
        new(
            after.Connections == before.Connections ? Connections : after.Connections,
            after.SocksSeconds == before.SocksSeconds ? SocksSeconds : after.SocksSeconds
        );

    /// <summary>Returns the limits as a connection takes them.</summary>
    public SshTunnelLimits ToLimits() =>
        new() { Connections = Connections, Request = TimeSpan.FromSeconds(SocksSeconds) };
}
