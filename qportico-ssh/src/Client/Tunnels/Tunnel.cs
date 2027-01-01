using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// Accepts connections and joins each to one on the other side.
/// </summary>
internal sealed class Tunnel : ISshTunnel
{
    /// <summary>The pause after a failed accept. It doubles with each one in a row.</summary>
    private static readonly TimeSpan _shortestPause = TimeSpan.FromMilliseconds(100);

    /// <summary>The longest pause after a failed accept.</summary>
    internal static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(5);

    /// <summary>The least pause between two warnings that the tunnel is full, or that the host holds too many.</summary>
    internal static readonly TimeSpan WarningPause = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A full tunnel ends a connection only after nothing has moved in it for this long: a slow answer has pauses.
    /// </summary>
    internal static readonly TimeSpan LeastSilence = TimeSpan.FromSeconds(30);

    private readonly IEntrance _entrance;
    private readonly Func<Place, Task<Link?>> _connect;
    private readonly int _most;
    private readonly BoundedLog _failedLog;
    private readonly BoundedLog _fullLog;
    private readonly BoundedLog _blockedLog;
    private readonly BoundedLog _acceptLog;
    private readonly Workers _workers;
    private readonly TimeProvider _time;
    private readonly CancellationToken _closed;
    private readonly Lock _stopLock = new();

    /// <summary>Freed by the last of <see cref="_running"/>, after <see cref="_stopping"/>.</summary>
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _ended = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>The one cancellation; set before the accept loop ends.</summary>
    private Task? _stopping;

    /// <summary>The accept loop and the open connections.</summary>
    private int _running = 1;

    /// <summary>The open connections.</summary>
    private readonly ConcurrentDictionary<Place, bool> _places = [];

    /// <summary>True from the warning until half of the places are free.</summary>
    private bool _full;

    private Tunnel(
        IEntrance entrance,
        Func<Place, Task<Link?>> connect,
        int most,
        IClientLog log,
        Workers workers,
        TimeProvider time,
        CancellationToken closed
    )
    {
        _entrance = entrance;
        _connect = connect;
        _most = most;
        // Whoever reaches the tunnel can cause each kind without end.
        _failedLog = new BoundedLog(log, time);
        _fullLog = new BoundedLog(log, time, 1, WarningPause);
        _blockedLog = new BoundedLog(log, time, 1, WarningPause);
        _acceptLog = new BoundedLog(log, time);
        _workers = workers;
        _time = time;
        _closed = closed;
        Stopped = _stop.Token;
        Listening = entrance.Listening;
    }

    public IReadOnlyList<EndPoint> Listening { get; }

    public CancellationToken Stopped { get; }

    /// <summary>The number of open connections, while the tunnel accepts.</summary>
    internal int Open => Volatile.Read(ref _running) - 1;

    /// <summary>The places of the open connections.</summary>
    internal IEnumerable<Place> Places => _places.Keys;

    /// <summary>Starts a tunnel.</summary>
    /// <param name="entrance">Accepts the connections; the tunnel disposes it.</param>
    /// <param name="connect">
    /// Opens the other side of an accepted connection, or returns null after it told the near side
    /// why not.
    /// </param>
    /// <param name="most">The most connections at a time.</param>
    /// <param name="log">Receives failed connections.</param>
    /// <param name="workers">Run the tunnel.</param>
    /// <param name="time">The clock.</param>
    /// <param name="closed">Stops the tunnel.</param>
    /// <exception cref="SshException">The program is closing.</exception>
    internal static Tunnel Start(
        IEntrance entrance,
        Func<Place, Task<Link?>> connect,
        int most,
        IClientLog log,
        Workers workers,
        TimeProvider time,
        CancellationToken closed
    )
    {
        var tunnel = new Tunnel(entrance, connect, most, log, workers, time, closed);
        if (!workers.TryStart("Tunnel", cancel => tunnel.AcceptAsync(cancel)))
        {
            entrance.Dispose();
            tunnel._stop.Dispose();
            throw new SshException(SshFailure.Other, "The program is closing.");
        }
        return tunnel;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _ended.Task.ConfigureAwait(false);
    }

    private Task StopAsync()
    {
        lock (_stopLock)
        {
            // Runs the callbacks on another thread, so none of them waits for the lock here.
            return _stopping ??= _stop.CancelAsync();
        }
    }

    private async Task AcceptAsync(CancellationToken closing)
    {
        try
        {
            await using var first = _closed.UnsafeRegister(_ => StopAsync(), null);
            await using var second = closing.UnsafeRegister(_ => StopAsync(), null);
            for (var pause = _shortestPause; ; )
            {
                try
                {
                    var near = await _entrance.AcceptAsync(Stopped).ConfigureAwait(false);
                    pause = _shortestPause;
                    if (!await HasPlaceAsync().ConfigureAwait(false))
                    {
                        near.RefuseAsFull();
                        continue;
                    }
                    var place = new Place(near, _time, Stopped);
                    Interlocked.Increment(ref _running);
                    _places[place] = true;
                    if (!_workers.TryStart("Tunnel connection", _ => ServeAsync(place)))
                    {
                        near.Dispose();
                        await LeaveAsync(place).ConfigureAwait(false);
                    }
                }
                catch (SocketException e)
                {
                    _acceptLog.Warning(
                        $"The tunnel at {Name} could not accept: {e.SocketErrorCode}"
                    );
                    if (IsBroken(e.SocketErrorCode))
                    {
                        break;
                    }
                    await Task.Delay(pause, _time, Stopped).ConfigureAwait(false);
                    pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
                }
            }
        }
        catch (Exception e) when (Stopped.IsCancellationRequested || e is ObjectDisposedException)
        {
            // Stopped, or the connection ended.
        }
        finally
        {
            _entrance.Dispose();
            await StopAsync().ConfigureAwait(false);
            End();
        }
    }

    /// <summary>
    /// Whether the listening socket itself is of no more use. Any other failure can pass, such as a shortage of
    /// sockets. The tunnel keeps its address for that time: another account could listen there instead and get what
    /// the user's programs send.
    /// </summary>
    private static bool IsBroken(SocketError error) =>
        error is SocketError.NotSocket or SocketError.InvalidArgument;

    /// <summary>
    /// Tells whether one more connection may open. A full tunnel ends the half-closed or stuck connection that has been
    /// silent the longest, at least for <see cref="LeastSilence"/>; without one it takes no more. The first time is a
    /// warning, which the window marks. The next one comes after half of the places were free and
    /// <see cref="WarningPause"/> is over. Called by the accept loop.
    /// </summary>
    private async Task<bool> HasPlaceAsync()
    {
        var open = Open;
        if (open >= _most)
        {
            // A warning that was dropped comes with a later client.
            _full =
                _full
                || _fullLog.TryWarning(
                    $"The tunnel at {Name} has {open} open connections, the most it takes; for a new "
                        + "one it ends one in which nothing moves any more, or refuses the new one"
                );
            if (FindSilent() is not { } longest)
            {
                return false;
            }
            var (silent, quiet) = longest;
            var reason = silent.IsHalfClosed
                ? "one side had ended its data"
                : "one side did not take its data";
            await silent.CutAsync().ConfigureAwait(false);
            _failedLog.Information(
                $"The full tunnel at {Name} ended a connection: {reason}, and nothing had moved for "
                    + $"{(long)quiet.TotalSeconds} s"
            );
            return true;
        }
        _full &= open > _most / 2;
        return true;
    }

    /// <summary>The connection a new one may replace, and how long nothing has moved in it.</summary>
    private (Place Place, TimeSpan Quiet)? FindSilent()
    {
        (Place, TimeSpan Quiet)? longest = null;
        foreach (var place in Places)
        {
            if (
                place.SilentSince is { } since
                && _time.GetElapsedTime(since) is var quiet
                && quiet >= LeastSilence
                && (longest is null || quiet > longest.Value.Quiet)
            )
            {
                longest = (place, quiet);
            }
        }
        return longest;
    }

    private async Task ServeAsync(Place place)
    {
        try
        {
            using (place.Near)
            {
                using var far = await ConnectAsync(place).ConfigureAwait(false);
                if (far is not null)
                {
                    await LinkRelay.RunAsync(place, far, _time).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e)
            when (place.Ended.IsCancellationRequested
                || e
                    is IOException
                        or SocketException
                        or ObjectDisposedException
                        or ArgumentException
            )
        {
            if (place.Ended.IsCancellationRequested)
            {
                return;
            }
            if (e is TunnelBlockedException)
            {
                _blockedLog.Warning($"The tunnel at {Name} refuses connections: {e.Message}");
            }
            else
            {
                _failedLog.Information(
                    $"A connection through the tunnel at {Name} failed: {ShownText.Of(e.Message)}"
                );
            }
        }
        finally
        {
            await LeaveAsync(place).ConfigureAwait(false);
        }
    }

    private async Task<Link?> ConnectAsync(Place place)
    {
        try
        {
            return await _connect(place).ConfigureAwait(false);
        }
        catch when (place.Ended.IsCancellationRequested || _closed.IsCancellationRequested)
        {
            // The end of the SSH connection can fail the dial before it stops the tunnel.
            // An end in order would look like an empty answer.
            place.Near.Abort();
            throw;
        }
    }

    private Task LeaveAsync(Place place) =>
        place.LeaveAsync(() =>
        {
            _places.TryRemove(place, out _);
            End();
        });

    /// <summary>The addresses. The host can have named one.</summary>
    private string Name => ShownText.Of(string.Join(", ", Listening));

    private void End()
    {
        if (Interlocked.Decrement(ref _running) == 0)
        {
            _stop.Dispose();
            _ended.SetResult();
        }
    }
}
