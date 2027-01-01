namespace QPortico.App.Connection;

/// <summary>Reads one entry of <c>ProxyJump</c>.</summary>
internal static class JumpName
{
    private const string _scheme = "ssh://";

    /// <summary>
    /// Reads <c>[user@]host[:port]</c> or <c>ssh://[user@]host[:port]</c>.
    /// </summary>
    /// <returns>
    /// The host; null for another text. In an address, a path, a parameter such as <c>;fingerprint=</c> and an encoded
    /// character count as damage: each could mean another host or user than it shows.
    /// </returns>
    internal static Destination? Parse(string text)
    {
        if (text.StartsWith(_scheme, StringComparison.OrdinalIgnoreCase))
        {
            text = text[_scheme.Length..];
            text = text.EndsWith('/') ? text[..^1] : text;
            if (text.AsSpan().ContainsAny("/;%?#"))
            {
                return null;
            }
        }
        return Destination.Parse(text);
    }
}
