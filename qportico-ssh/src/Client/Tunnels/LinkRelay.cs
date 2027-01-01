using System.Net.Sockets;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>Copies between the two sides of a tunneled connection until both directions have ended.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>The end of one side's data leaves the other direction open.</item>
/// <item>A side that fails while it is read is gone: both links are aborted.</item>
/// <item>The system tells once of a reset or of a peer that is silent for too long. When a write gets it, the read of
/// that side finds an end in order, so the relay keeps the write's error and aborts the other side all the same.</item>
/// <item>A side that takes no more data can still have sent some, which must arrive. So the other side is read on
/// and its data dropped: closing a socket with unread data would reset it, and take what is under way to it
/// along.</item>
/// </list>
/// </remarks>
internal sealed class LinkRelay
{
    /// <summary>How long data is still dropped after the other direction has ended.</summary>
    internal static readonly TimeSpan DropLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the end of a side's data waits for a write to that side, which may tell of a failure. A write to a dead
    /// side ends at once; one that takes longer waits for a slow reader.
    /// </summary>
    internal static readonly TimeSpan FailureLimit = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The most of one read and write: two packets to the host. With one, the relay and the send flow wait for each
    /// other at every packet. A longer part costs a pinned array for each write to the host.
    /// </summary>
    internal const int Part = 64 * 1024;

    private readonly CancellationTokenSource _dropping;
    private readonly Place _place;
    private readonly TimeProvider _time;

    /// <summary>Held by a write to the near side, and by one to the far side.</summary>
    private readonly (SemaphoreSlim Near, SemaphoreSlim Far) _writing = (new(1), new(1));

    /// <summary>The side a write has found broken.</summary>
    private volatile Link? _broken;

    private LinkRelay(CancellationTokenSource dropping, Place place, TimeProvider time) =>
        (_dropping, _place, _time) = (dropping, place, time);

    /// <summary>Runs until both directions have ended. The caller disposes the links.</summary>
    /// <param name="place">Has one side, learns what moves, and aborts both sides when it ends.</param>
    /// <param name="far">The other side.</param>
    /// <param name="time">Measures <see cref="DropLimit"/> and <see cref="FailureLimit"/>.</param>
    internal static async Task RunAsync(Place place, Link far, TimeProvider time)
    {
        // Disposing ends a read or write that waits.
        await using var stop = place.Ended.UnsafeRegister(
            _ =>
            {
                place.Near.Abort();
                far.Abort();
            },
            null
        );
        using var dropping = new CancellationTokenSource(Timeout.InfiniteTimeSpan, time);
        var relay = new LinkRelay(dropping, place, time);
        var there = relay.CopyAsync(place.Near, far);
        var back = relay.CopyAsync(far, place.Near);
        await Task.WhenAny(there, back).ConfigureAwait(false);
        dropping.CancelAfter(DropLimit);
        await Task.WhenAll(there, back).ConfigureAwait(false);
    }

    private async Task CopyAsync(Link from, Link to)
    {
        var buffer = new byte[Part];
        try
        {
            while (await from.Stream.ReadAsync(buffer).ConfigureAwait(false) is > 0 and var count)
            {
                if (!await TryWriteAsync(to, buffer.AsMemory(0, count)).ConfigureAwait(false))
                {
                    _place.HalfClose();
                    await DropAsync(from, buffer).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (Exception e) when (IsEnd(e))
        {
            from.Abort();
            to.Abort();
            return;
        }
        var hasFailed = await HasFailedAsync(from).ConfigureAwait(false);
        // Before the wait below, which a host that takes no data never ends.
        _place.HalfClose();
        try
        {
            // The channel of the host sends on after a write: disposing it now would drop the rest.
            await to.Stream.FlushAsync().ConfigureAwait(false);
            if (!hasFailed)
            {
                to.EndWriting();
            }
        }
        catch (Exception e) when (IsEnd(e))
        {
            // It takes nothing more in any case. The other direction finds out whether it is gone.
        }
        if (hasFailed)
        {
            from.Abort();
            to.Abort();
        }
    }

    /// <summary>Whether the end of a side's data was a failure that a write was told of.</summary>
    private async Task<bool> HasFailedAsync(Link side)
    {
        var writing = Writing(side);
        if (!await writing.WaitAsync(0).ConfigureAwait(false))
        {
            using var limit = new CancellationTokenSource(FailureLimit, _time);
            try
            {
                await writing.WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The side lives: the write waits for it.
                return false;
            }
        }
        writing.Release();
        return _broken == side;
    }

    private SemaphoreSlim Writing(Link side) => side == _place.Near ? _writing.Near : _writing.Far;

    private async Task<bool> TryWriteAsync(Link to, ReadOnlyMemory<byte> data)
    {
        var hasMoved = false;
        var writing = Writing(to);
        await writing.WaitAsync().ConfigureAwait(false);
        _place.StartWrite();
        try
        {
            await to.Stream.WriteAsync(data).ConfigureAwait(false);
            return hasMoved = true;
        }
        catch (Exception e) when (IsEnd(e))
        {
            // The other direction ends in its own way.
            if (IsBroken(e))
            {
                _broken = to;
            }
            return false;
        }
        finally
        {
            _place.EndWrite(hasMoved);
            writing.Release();
        }
    }

    private async Task DropAsync(Link from, Memory<byte> buffer)
    {
        try
        {
            while (await from.Stream.ReadAsync(buffer, _dropping.Token).ConfigureAwait(false) > 0)
            {
                // Dropped.
            }
        }
        catch (OperationCanceledException)
        {
            // It has had its time.
        }
    }

    /// <summary>
    /// Whether the side did not end in order. On Linux a write after such an end finds a broken pipe, which is <see
    /// cref="SocketError.Shutdown"/>.
    /// </summary>
    private static bool IsBroken(Exception e) =>
        (e as SocketException ?? e.InnerException as SocketException)?.SocketErrorCode
            is not (null or SocketError.Shutdown);

    private static bool IsEnd(Exception e) =>
        e is IOException or SocketException or ObjectDisposedException;
}
