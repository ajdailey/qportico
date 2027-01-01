using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Carries one connection to a port, until it goes silent without closing it.</summary>
internal sealed class Relay : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _running;
    private volatile bool _silent;

    internal Relay(int port)
    {
        _listener.Start();
        _running = RunAsync(port);
    }

    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Drops everything from now on.</summary>
    internal void GoSilent() => _silent = true;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task RunAsync(int port)
    {
        try
        {
            using var near = await _listener.AcceptTcpClientAsync(_stop.Token);
            using var far = new TcpClient();
            await far.ConnectAsync(IPAddress.Loopback, port, _stop.Token);
            await Task.WhenAll(
                CopyAsync(near.GetStream(), far.GetStream()),
                CopyAsync(far.GetStream(), near.GetStream())
            );
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // The end of the test.
        }
    }

    private async Task CopyAsync(NetworkStream from, NetworkStream to)
    {
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await from.ReadAsync(buffer, _stop.Token)) > 0)
        {
            if (!_silent)
            {
                await to.WriteAsync(buffer.AsMemory(0, count), _stop.Token);
            }
        }
        // Not the end of the other direction: a silent host does not close.
        await Task.Delay(Timeout.Infinite, _stop.Token);
    }
}
