using System.Text;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Proxy;

/// <summary>
/// One request to a proxy whose whole answer is there before the request. What the host sends follows the
/// answer in the same write.
/// </summary>
internal sealed class Talk : IDisposable
{
    internal static readonly byte[] Greeting = "SSH-2.0-mock\r\n"u8.ToArray();

    private readonly DuplexStream _near;
    private readonly DuplexStream _far;

    /// <param name="answer">What the proxy sends.</param>
    /// <param name="chunk">The most bytes of one read.</param>
    /// <param name="closes">Whether it closes the connection at once, so that no request arrives.</param>
    internal Talk(byte[] answer, int chunk = int.MaxValue, bool closes = false)
    {
        (_near, _far) = DuplexStream.Create(chunk);
        var written = _far.WriteAsync(closes ? answer : [.. answer, .. Greeting]);
        Assert.True(written.IsCompletedSuccessfully);
        if (closes)
        {
            _far.Dispose();
        }
        Stream = new ProxyStream(_near, CancellationToken.None);
    }

    internal ProxyStream Stream { get; }

    /// <summary>Checks that the next byte of the connection is the host's first one.</summary>
    internal async Task CheckNothingLostAsync()
    {
        var next = new byte[Greeting.Length];
        await _near.ReadExactlyAsync(next, CancellationToken.None).AsTask().Bounded();
        Assert.Equal(Greeting, next);
    }

    /// <summary>What the client has sent. The connection is closed then.</summary>
    internal async Task<byte[]> SentAsync()
    {
        _near.Dispose();
        using var sent = new MemoryStream();
        await _far.CopyToAsync(sent, CancellationToken.None).Bounded();
        return sent.ToArray();
    }

    internal async Task<string> SentTextAsync() => Encoding.UTF8.GetString(await SentAsync());

    public void Dispose()
    {
        _near.Dispose();
        _far.Dispose();
    }
}
