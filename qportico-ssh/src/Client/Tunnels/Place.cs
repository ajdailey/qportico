namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// The place of one connection in a full or free tunnel. It knows whether one direction is over or stuck, and since
/// when nothing has moved, so that a full tunnel can end the connection nobody misses.
/// </summary>
/// <remarks>
/// A program that has closed its socket looks like one that has only ended its data: TCP has one sign for both. So
/// the sign alone ends nothing. While one side does not take its data, nobody reads the other, and its end goes
/// unseen.
/// </remarks>
internal sealed class Place
{
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _cut;
    private readonly TaskCompletionSource _left = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private Task? _cutting;
    private bool _hasLeft;
    private volatile bool _isHalfClosed;

    /// <summary>The directions in which a write is under way.</summary>
    private int _writes;
    private long _lastMove;

    /// <summary>Takes a place.</summary>
    /// <param name="near">The connection that was accepted.</param>
    /// <param name="time">The clock.</param>
    /// <param name="stopped">The tunnel has stopped.</param>
    internal Place(Link near, TimeProvider time, CancellationToken stopped)
    {
        (Near, _time) = (near, time);
        _cut = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        Ended = _cut.Token;
    }

    internal Link Near { get; }

    /// <summary>The connection has to end: the tunnel has stopped, or needs the place.</summary>
    internal CancellationToken Ended { get; }

    /// <summary>
    /// Since when nothing has moved; null while both directions are open and neither has data on its way.
    /// </summary>
    internal long? SilentSince =>
        _isHalfClosed || Volatile.Read(ref _writes) > 0 ? Volatile.Read(ref _lastMove) : null;

    /// <summary>Whether one direction is over.</summary>
    internal bool IsHalfClosed => _isHalfClosed;

    /// <summary>One direction is over.</summary>
    internal void HalfClose()
    {
        if (!_isHalfClosed)
        {
            Move();
            _isHalfClosed = true;
        }
    }

    /// <summary>Data has come from one side and goes to the other.</summary>
    internal void StartWrite()
    {
        // Before the count: a look in between must not see an old time.
        Move();
        Interlocked.Increment(ref _writes);
    }

    /// <summary>The write has ended.</summary>
    /// <param name="hasMoved">Whether the other side has taken the data.</param>
    internal void EndWrite(bool hasMoved)
    {
        if (hasMoved)
        {
            Move();
        }
        Interlocked.Decrement(ref _writes);
    }

    private void Move() => Volatile.Write(ref _lastMove, _time.GetTimestamp());

    /// <summary>Ends the connection. Returns once the place is free.</summary>
    internal async Task CutAsync()
    {
        lock (_lock)
        {
            if (!_hasLeft)
            {
                _cutting ??= _cut.CancelAsync();
            }
        }
        await _left.Task.ConfigureAwait(false);
    }

    /// <summary>The connection has ended. Called once, when nothing of it runs any more.</summary>
    /// <param name="free">Frees the place.</param>
    internal async Task LeaveAsync(Action free)
    {
        Task? cutting;
        lock (_lock)
        {
            _hasLeft = true;
            cutting = _cutting;
        }
        if (cutting is not null)
        {
            await cutting.ConfigureAwait(false);
        }
        _cut.Dispose();
        free();
        _left.SetResult();
    }
}
