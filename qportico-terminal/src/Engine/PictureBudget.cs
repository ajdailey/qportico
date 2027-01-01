namespace QPortico.Terminal.Engine;

/// <summary>Limits the memory of the pictures of all terminals together. Any thread may call it.</summary>
/// <param name="most">The bytes.</param>
internal sealed class PictureBudget(long most = PictureBudget.Most)
{
    /// <summary>The bytes, unless a test sets fewer.</summary>
    internal const long Most = 256 << 20;

    private long _used;

    /// <summary>The bytes in use.</summary>
    internal long Used => Interlocked.Read(ref _used);

    /// <summary>Takes memory.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>False when less is left; nothing is taken then.</returns>
    internal bool TryTake(long bytes)
    {
        var used = Used;
        while (used + bytes <= most)
        {
            var found = Interlocked.CompareExchange(ref _used, used + bytes, used);
            if (found == used)
            {
                return true;
            }
            used = found;
        }
        return false;
    }

    /// <summary>Gives memory back.</summary>
    /// <param name="bytes">The bytes.</param>
    internal void Give(long bytes) => Interlocked.Add(ref _used, -bytes);
}
