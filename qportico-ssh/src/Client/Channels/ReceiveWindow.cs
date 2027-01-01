using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// What the host may send on one channel (RFC 4254 Sec 5.2). The reader gives room back, half a window at a
/// time. The channel guards it.
/// </summary>
/// <param name="size">The data the host can send ahead of the reader.</param>
internal sealed class ReceiveWindow(int size)
{
    /// <summary>What the host may still send.</summary>
    private int _left = size;

    /// <summary>What was read since the last grant.</summary>
    private int _read;

    /// <summary>All data of the host, all that was read or dropped, and all grants: for the failure below.</summary>
    private (long Received, long Released, long Granted) _total;

    internal int Size { get; } = size;

    /// <summary>What the host is to be granted; it grows until the grant is sent.</summary>
    internal int Grant { get; private set; }

    /// <summary>Data has arrived.</summary>
    /// <exception cref="ProtocolException">
    /// It is more than the host may send. The message has the counts, which tell whose is wrong.
    /// </exception>
    internal void Use(int count)
    {
        _total.Received += count;
        if (count > _left)
        {
            throw new ProtocolException(
                "The host sends more data than its window allows: "
                    + $"{_total.Received} bytes, {count} of them now; window {Size}, granted "
                    + $"{_total.Granted}, read or dropped {_total.Released}."
            );
        }
        _left -= count;
    }

    /// <summary>Data was read, or dropped.</summary>
    internal void Release(int count)
    {
        _read += count;
        _total.Released += count;
        if (_read >= Size / 2)
        {
            Grant += _read;
            _read = 0;
        }
    }

    /// <summary>Takes the grant to send it. From here on the host can use it.</summary>
    internal int TakeGrant()
    {
        var bytes = Grant;
        Grant = 0;
        _left += bytes;
        _total.Granted += bytes;
        return bytes;
    }
}
