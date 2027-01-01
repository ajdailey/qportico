using System.Text;

namespace QPortico.App.I18n;

/// <summary>Access keys in labels: <c>_</c> marks the next character, <c>__</c> is one <c>_</c>.</summary>
public static class Mnemonics
{
    /// <summary>
    /// Makes text from a host or the user show as it is in a label that reads access keys.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string Literal(string text) => text.Replace("_", "__", StringComparison.Ordinal);

    /// <summary>Returns the access key of a label in upper case, or null.</summary>
    /// <param name="label">The label.</param>
    public static char? Key(string label)
    {
        for (var i = 0; i + 1 < label.Length; i++)
        {
            if (label[i] == '_' && label[++i] != '_')
            {
                return char.ToUpperInvariant(label[i]);
            }
        }
        return null;
    }

    /// <summary>Returns a label's text without its marks.</summary>
    /// <param name="label">The label.</param>
    public static string Plain(string label)
    {
        var plain = new StringBuilder(label.Length);
        for (var i = 0; i < label.Length; i++)
        {
            if (label[i] == '_' && i + 1 < label.Length)
            {
                i++;
            }
            plain.Append(label[i]);
        }
        return plain.ToString();
    }
}
