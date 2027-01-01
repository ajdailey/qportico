using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// Returns what it receives. It answers the end of the input with <see cref="Goodbye"/>, which
/// arrives only when a tunnel keeps one direction open after the other has ended.
/// </summary>
internal sealed class EchoServer : IAsyncDisposable
{
    internal const string Goodbye = "goodbye";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentBag<Task> _serving = [];
    private readonly Task _accepting;

    internal EchoServer()
    {
        _listener.Start();
        _accepting = AcceptAsync();
    }

    internal DnsEndPoint Address =>
        new("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port, AddressFamily.InterNetwork);

    /// <summary>The connections, each complete once it has ended.</summary>
    internal IReadOnlyCollection<Task> Connections => _serving;

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        await _accepting;
        await Task.WhenAll(_serving).Bounded();
    }

    private async Task AcceptAsync()
    {
        while (await ClientListener.NextAsync(_listener) is { } client)
        {
            _serving.Add(ServeAsync(client));
        }
    }

    private static async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                await stream.CopyToAsync(stream);
                await stream.WriteAsync("goodbye"u8.ToArray());
            }
            catch (IOException)
            {
                // The tunnel closed it.
            }
        }
    }
}
