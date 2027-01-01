namespace QPortico.Terminal.Engine;

/// <summary>
/// OSC 8: the link of the text that follows. Each of these strings ends the link before it, also
/// one that is refused, so that text never belongs to an earlier address.
/// </summary>
/// <param name="screen">Holds the current link in its style.</param>
/// <param name="links">The links.</param>
/// <param name="budget">Counts the work.</param>
internal sealed class LinkCommand(Screen screen, LinkTable links, WorkBudget budget)
{
    /// <summary>The longest address in bytes.</summary>
    internal const int LongestAddress = 2083;

    /// <summary>The longest id in bytes. A link with a longer one counts as one without.</summary>
    internal const int LongestId = 250;

    /// <summary>The longest link as the table stores it: address, separator and id.</summary>
    internal const int Longest = LongestAddress + 1 + LongestId;

    /// <summary>
    /// Follows the address when there is an id. No address has this byte, so the two cannot be
    /// confused with another address.
    /// </summary>
    internal const byte Separator = 0;

    /// <summary>Starts or ends a link.</summary>
    /// <param name="command">The string: parameters, a semicolon and the address.</param>
    internal void Act(SystemCommand command)
    {
        screen.EndLink();
        var end = command.Text.IndexOf((byte)';');
        if (end < 0 || command.HadControls)
        {
            return;
        }
        var address = command.Text[(end + 1)..];
        if (
            address.Length is 0 or > LongestAddress
            || address.ContainsAnyExceptInRange((byte)0x21, (byte)0x7E)
        )
        {
            return;
        }
        var id = Id(command.Text[..end]);
        Span<byte> link = stackalloc byte[Longest];
        address.CopyTo(link);
        var length = address.Length;
        if (id.Length is > 0 and <= LongestId)
        {
            link[length] = Separator;
            id.CopyTo(link[(length + 1)..]);
            length += 1 + id.Length;
        }
        screen.Style = screen.Style with { Link = links.Add(link[..length], screen, budget) };
    }

    /// <summary>Ends the current link for a string that was cut.</summary>
    internal void End() => screen.EndLink();

    /// <summary>Gives the value of the first <c>id=</c> in a list that colons separate.</summary>
    private static ReadOnlySpan<byte> Id(ReadOnlySpan<byte> parameters)
    {
        foreach (var part in parameters.Split((byte)':'))
        {
            if (parameters[part].StartsWith("id="u8))
            {
                return parameters[part]["id="u8.Length..];
            }
        }
        return [];
    }
}
