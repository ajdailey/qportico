namespace QPortico.Ui.Platform;

/// <summary>What the keys of one layout type. It does not change.</summary>
internal sealed class KeySignTable
{
    private readonly KeySigns?[] _keys;

    /// <summary>Reads a layout.</summary>
    /// <param name="count">The number of keys; they count from 0.</param>
    /// <param name="read">Returns what a key types alone, or with Shift.</param>
    internal KeySignTable(int count, Func<int, bool, string?> read)
    {
        _keys = new KeySigns?[count];
        for (var key = 0; key < count; key++)
        {
            _keys[key] = Printable(read(key, false)) is { } alone
                ? new KeySigns(alone, Printable(read(key, true)))
                : null;
        }
    }

    /// <summary>What a key types, or null for a key that types nothing and for one that is not in the table.</summary>
    internal KeySigns? this[ulong key] => key < (ulong)_keys.Length ? _keys[key] : null;

    private static string? Printable(string? text) =>
        string.IsNullOrEmpty(text) || char.IsControl(text[0]) ? null : text;
}
