namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Marks the channels of one tunnel, so that <see cref="ChannelTable"/> can count those we have given up and the host
/// still holds: it has not answered the request for them, or has not closed them. They count against their tunnel only.
/// </summary>
/// <param name="connections">The most open connections of the tunnel.</param>
internal sealed class TunnelChannels(int connections)
{
    /// <summary>
    /// The channels past the number of connections. All of a full tunnel can end at once, and programs that leave
    /// while the host connects must not shut the tunnel soon.
    /// </summary>
    internal const int Spare = 512;

    /// <summary>The most the host may hold. Past that the tunnel opens no more.</summary>
    internal int MostHeld => connections + Spare;
}
