using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// Several entrances as one. One caller at a time accepts, and that caller disposes it: it has no lock.
/// </summary>
/// <param name="parts">The entrances. They belong to this one. Disposing a part ends its accept.</param>
internal sealed class JoinedEntrance(IReadOnlyList<IEntrance> parts) : IEntrance
{
    /// <summary>
    /// The accept under way at each part. It outlives a call that returns the connection of another part, or that is
    /// canceled.
    /// </summary>
    private readonly Task<Link>?[] _accepts = new Task<Link>?[parts.Count];

    /// <summary>The part whose connection goes first, so that a busy one does not keep the others waiting.</summary>
    private int _first;

    public IReadOnlyList<EndPoint> Listening { get; } =
    [.. parts.SelectMany(each => each.Listening)];

    public async Task<Link> AcceptAsync(CancellationToken cancel)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            _accepts[i] ??= parts[i].AcceptAsync(CancellationToken.None);
        }
        await Task.WhenAny(_accepts!).WaitAsync(cancel).ConfigureAwait(false);
        while (_accepts[_first] is not { IsCompleted: true })
        {
            _first = (_first + 1) % parts.Count;
        }
        var accept = _accepts[_first]!;
        _accepts[_first] = null;
        _first = (_first + 1) % parts.Count;
        return await accept.ConfigureAwait(false);
    }

    public void Dispose()
    {
        foreach (var part in parts)
        {
            part.Dispose();
        }
        for (var i = 0; i < parts.Count; i++)
        {
            if (_accepts[i] is { } accept)
            {
                _accepts[i] = null;
#pragma warning disable CA2025 // The end of the parts is what ends it.
                _ = DropAsync(accept);
#pragma warning restore CA2025
            }
        }
    }

    /// <summary>Closes a connection that was accepted and that nobody takes any more.</summary>
    private static async Task DropAsync(Task<Link> accept)
    {
        try
        {
            (await accept.ConfigureAwait(false)).Dispose();
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The usual end: no connection had come.
        }
    }
}
