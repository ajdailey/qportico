namespace QPortico.App.Hosts;

/// <summary>Finds hosts by what the user types: each word must be in one of their texts, letter case aside.</summary>
internal sealed class HostSearch
{
    private readonly string[] _words;

    /// <summary>Takes a text; without a word every host is a hit.</summary>
    internal HostSearch(string text) =>
        _words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether it looks for anything.</summary>
    internal bool IsActive => _words.Length > 0;

    /// <summary>Whether a host with these texts is a hit.</summary>
    internal bool Finds(params ReadOnlySpan<string?> texts)
    {
        foreach (var word in _words)
        {
            if (!Has(texts, word))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Has(ReadOnlySpan<string?> texts, string word)
    {
        foreach (var text in texts)
        {
            if (text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }
        return false;
    }
}
