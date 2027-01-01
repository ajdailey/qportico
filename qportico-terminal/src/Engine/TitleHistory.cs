using System.Globalization;
using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>Holds the title and the titles a program saved to restore later.</summary>
internal sealed class TitleHistory
{
    /// <summary>The longest title.</summary>
    internal const int Longest = 256;

    /// <summary>The number of saved titles; one more drops the oldest.</summary>
    internal const int MostSaved = 10;

    private readonly List<string> _saved = [];
    private string _reported = "";

    /// <summary>The title.</summary>
    internal string Current { get; private set; } = "";

    /// <summary>Sets the title, cleaned.</summary>
    /// <param name="title">The title as the program sent it.</param>
    internal void Set(string title) => Current = Clean(title);

    /// <summary>Saves the title.</summary>
    internal void Save()
    {
        if (_saved.Count == MostSaved)
        {
            _saved.RemoveAt(0);
        }
        _saved.Add(Current);
    }

    /// <summary>Sets the title saved last, if there is one.</summary>
    internal void Restore()
    {
        if (_saved.Count > 0)
        {
            Current = _saved[^1];
            _saved.RemoveAt(_saved.Count - 1);
        }
    }

    /// <summary>Returns true once after the title changed.</summary>
    internal bool TakeChange()
    {
        if (_reported == Current)
        {
            return false;
        }
        _reported = Current;
        return true;
    }

    /// <summary>
    /// Removes control characters, line separators and invisible format characters, among them the
    /// bidirectional overrides, and cuts the title. The joiners that emoji and some scripts need
    /// stay.
    /// </summary>
    private static string Clean(string title)
    {
        var clean = new StringBuilder();
        foreach (var character in title.EnumerateRunes())
        {
            var dropped =
                character.Value is not (0x200C or 0x200D)
                && Rune.GetUnicodeCategory(character)
                    is UnicodeCategory.Control
                        or UnicodeCategory.Format
                        or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator;
            if (dropped)
            {
                continue;
            }
            if (clean.Length + character.Utf16SequenceLength > Longest)
            {
                break;
            }
            clean.Append(character);
        }
        return clean.ToString();
    }
}
