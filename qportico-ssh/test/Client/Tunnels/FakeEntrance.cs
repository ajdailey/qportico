using System.Net;
using System.Threading.Channels;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>An address without a socket. The test makes its connections.</summary>
internal sealed class FakeEntrance(IPEndPoint address) : IEntrance
{
    private readonly Channel<Link> _waiting = Channel.CreateUnbounded<Link>();

    internal bool IsDisposed { get; private set; }

    public IReadOnlyList<EndPoint> Listening { get; } = [address];

    /// <summary>Has a connection, which whoever accepts it disposes.</summary>
    internal FakeLink Connect()
    {
        var link = new FakeLink();
        Assert.True(_waiting.Writer.TryWrite(link));
        return link;
    }

    public async Task<Link> AcceptAsync(CancellationToken cancel)
    {
        try
        {
            return await _waiting.Reader.ReadAsync(cancel);
        }
        catch (ChannelClosedException e)
        {
            throw new ObjectDisposedException("The entrance is closed.", e);
        }
    }

    public void Dispose()
    {
        IsDisposed = true;
        _waiting.Writer.TryComplete();
    }
}
