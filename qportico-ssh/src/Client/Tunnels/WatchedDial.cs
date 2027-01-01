namespace QPortico.Ssh.Client.Tunnels;

/// <summary>What the far side of a link does first.</summary>
internal enum FirstSign
{
    /// <summary>It sends data, which is still to be read.</summary>
    Data,

    /// <summary>It sends no data: it has closed, or ended its data only.</summary>
    End,

    /// <summary>It has broken off.</summary>
    Gone,
}

/// <summary>
/// Lets the host connect while it watches the program that asked for it, so that one that leaves does not hold its
/// place until the host answers. It takes none of the program's data. After a program has sent data, nobody sees it
/// leave before that data is read.
/// </summary>
internal static class WatchedDial
{
    /// <summary>Connects.</summary>
    /// <param name="place">The program's place.</param>
    /// <param name="endLeaves">
    /// Whether a program that ends its data has left: one that waits for the answer of a proxy. In a local tunnel it
    /// can still want what the target sends.
    /// </param>
    /// <param name="dial">Lets the host connect.</param>
    /// <exception cref="IOException">The program has left.</exception>
    internal static async Task<Link> RunAsync(
        Place place,
        bool endLeaves,
        Func<CancellationToken, Task<Link>> dial
    )
    {
        using var left = CancellationTokenSource.CreateLinkedTokenSource(place.Ended);
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(place.Ended);
        var hasLeft = false;
        var isGone = false;
        var watching = WatchAsync();
        Link far;
        try
        {
            far = await dial(left.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (Volatile.Read(ref hasLeft) && !place.Ended.IsCancellationRequested)
        {
            throw new IOException("The program left while the host was connecting.");
        }
        finally
        {
            await connected.CancelAsync().ConfigureAwait(false);
            await watching.ConfigureAwait(false);
        }
        if (isGone)
        {
            // The system tells of a reset once. The next read would see an end in order, and the host with it.
            far.Abort();
            throw new IOException("The program left when the host had connected.");
        }
        return far;

        async Task WatchAsync()
        {
            FirstSign sign;
            try
            {
                sign = await place.Near.FirstSignAsync(connected.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The host has answered first.
                return;
            }
            isGone = sign == FirstSign.Gone;
            if (isGone || (sign == FirstSign.End && endLeaves))
            {
                Volatile.Write(ref hasLeft, true);
                await left.CancelAsync().ConfigureAwait(false);
            }
            else if (sign == FirstSign.End)
            {
                place.HalfClose();
            }
        }
    }
}
