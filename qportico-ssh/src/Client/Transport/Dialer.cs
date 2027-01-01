using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Connects straight to a host: to each of its addresses in turn, in the order the system gives them.
/// </summary>
internal sealed class Dialer(IClientLog log, TimeProvider time) : IDialer
{
    /// <summary>Finds the addresses of a name; a test gives its own.</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } =
        Dns.GetHostAddressesAsync;

    /// <summary>The only kind of address to try; null for every kind.</summary>
    internal AddressFamily? Family { get; init; }

    /// <summary>Connects to one address; a test gives its own.</summary>
    internal Func<IPEndPoint, CancellationToken, Task<Stream>> Connect { get; init; } = OpenAsync;

    /// <summary>
    /// Connects to the first address that answers. While others remain, an address gets its share of
    /// the time left, so that a silent one does not use up all of it.
    /// </summary>
    public async Task<Dialed> DialAsync(
        string host,
        int port,
        TimeSpan left,
        CancellationToken cancel
    )
    {
        var since = time.GetTimestamp();
        var addresses = await FindAsync(host, cancel).ConfigureAwait(false);
        Exception? last = null;
        for (var i = 0; i < addresses.Length; i++)
        {
            var others = addresses.Length - i - 1;
            var share = (left - time.GetElapsedTime(since)) / (others + 1);
            // The last one has no limit but the caller's, whose token says that the time is up.
            using var own = new CancellationTokenSource(
                others == 0 ? Timeout.InfiniteTimeSpan
                    : share > TimeSpan.Zero ? share
                    : TimeSpan.Zero,
                time
            );
            using var both = CancellationTokenSource.CreateLinkedTokenSource(own.Token, cancel);
            try
            {
                var peer = new IPEndPoint(addresses[i], port);
                var stream = await Connect(peer, both.Token).ConfigureAwait(false);
                return new Dialed(stream, peer.ToString(), peer);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
                last = e;
                log.Information($"No answer from {addresses[i]}: {e.Message}");
            }
        }
        throw new SshException(
            SshFailure.Unreachable,
            $"No connection to {host} port {port}: {last?.Message ?? "it has no address"}",
            last
        );
    }

    private async Task<IPAddress[]> FindAsync(string host, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            // The system would answer with the addresses of this computer.
            throw new SshException(SshFailure.Unreachable, "The host name is empty.");
        }
        try
        {
            var all = await Resolve(host, cancel).ConfigureAwait(false);
            IPAddress[] usable =
            [
                .. all.Where(each => Family is null || each.AddressFamily == Family),
            ];
            return usable.Length > 0 || all.Length == 0
                ? usable
                : throw new SshException(
                    SshFailure.Unreachable,
                    $"{host} has no address of the kind {Family}."
                );
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            throw new SshException(SshFailure.Unreachable, $"{host}: {e.Message}", e);
        }
    }

    private static async Task<Stream> OpenAsync(IPEndPoint peer, CancellationToken cancel)
    {
#pragma warning disable CA2000 // The stream owns it, or the catch below disposes it.
        var socket = new Socket(peer.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
#pragma warning restore CA2000
        try
        {
            // A keystroke must not wait for the answer to the one before it.
            socket.NoDelay = true;
            await socket.ConnectAsync(peer, cancel).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
