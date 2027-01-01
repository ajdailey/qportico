using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// Owns every private key of one login from the moment it exists. The login disposes the ring in a
/// <c>finally</c>, which clears them all. A worker that ends later than the login finds the ring closed,
/// and its key is cleared at once. Callable from any thread.
/// </summary>
internal sealed class KeyRing : IDisposable
{
    private readonly Lock _lock = new();
    private readonly List<PrivateKey> _keys = [];
    private bool _closed;

    /// <summary>Takes a key over.</summary>
    /// <returns>False when the login has ended; the key is cleared then.</returns>
    internal bool TryAdd(PrivateKey key)
    {
        lock (_lock)
        {
            if (!_closed)
            {
                _keys.Add(key);
                return true;
            }
        }
        key.Dispose();
        return false;
    }

    /// <summary>Clears a key that is not needed any more, unless it has another owner.</summary>
    internal void Remove(PrivateKey key)
    {
        if (GiveUp(key))
        {
            key.Dispose();
        }
    }

    /// <summary>Lets go of a key without clearing it.</summary>
    /// <returns>Whether it was here; the caller then owns it.</returns>
    internal bool GiveUp(PrivateKey key)
    {
        lock (_lock)
        {
            return _keys.Remove(key);
        }
    }

    public void Dispose()
    {
        List<PrivateKey> keys;
        lock (_lock)
        {
            _closed = true;
            keys = [.. _keys];
            _keys.Clear();
        }
        keys.ForEach(key => key.Dispose());
    }
}
