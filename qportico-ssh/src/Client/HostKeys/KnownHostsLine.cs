using System.Text;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>What a line says about its key.</summary>
internal enum LineKind
{
    /// <summary>The host's own key.</summary>
    Key,

    /// <summary>The key of an authority for certificates; never one of a host.</summary>
    Authority,

    /// <summary>
    /// The key of an authority for the host on another port. It vouches for nothing, and shows that the host can
    /// have a certificate.
    /// </summary>
    AuthorityElsewhere,

    /// <summary>A key that must never be accepted.</summary>
    Revoked,
}

/// <summary>Why a line has no effect.</summary>
internal enum LineProblem
{
    /// <summary>It begins with <c>@</c> and a word we do not know.</summary>
    UnknownMarker,

    /// <summary>Its names are hashed or written in a way that nothing matches.</summary>
    UnreadableName,

    /// <summary>It revokes a key of a type we do not know, which can be a typing error.</summary>
    UnknownKeyType,
}

/// <summary>A line of a known-hosts file that is about the host (sshd(8)).</summary>
/// <param name="Kind">What it says.</param>
/// <param name="Key">Its key; null when it cannot be read.</param>
/// <param name="EveryHost">Whether its names are the lone pattern <c>*</c>.</param>
internal sealed record KnownHostsLine(LineKind Kind, KnownKey? Key, bool EveryHost)
{
    /// <summary>Whether it was meant to revoke a key, and its marker is misspelled. It has no key then.</summary>
    internal bool IsMisspelled { get; init; }

    /// <summary>What a marker begins with that was meant to be <c>@revoked</c>.</summary>
    private static ReadOnlySpan<byte> _shortMarker => "@revoke"u8;

    /// <summary>Its place in the file, from 1.</summary>
    internal int Number { get; init; }

    /// <summary>Reads a line.</summary>
    /// <param name="line">The line without its end.</param>
    /// <param name="name">The host.</param>
    /// <param name="steps">Grows by the comparisons made for its names.</param>
    /// <param name="hashed">Whether the line hides its name.</param>
    /// <param name="problem">Why the line has no effect although it could be about the host; else null.</param>
    /// <returns>
    /// The line, or null when it says nothing about the host: a comment, another host, a marker we do
    /// not know, or names that cannot be read. A line that revokes a key is returned in that last
    /// case too, because it can mean the key the host shows.
    /// </returns>
    internal static KnownHostsLine? Read(
        ReadOnlySpan<byte> line,
        KnownHostsName name,
        ref long steps,
        out bool hashed,
        out LineProblem? problem
    )
    {
        (hashed, problem) = (false, null);
        var rest = line.TrimEnd((byte)'\r');
        var first = NextField(ref rest);
        if (first.IsEmpty || first.StartsWith("#"u8))
        {
            return null;
        }
        var kind = LineKind.Key;
        var isMisspelled = false;
        if (first.StartsWith("@"u8))
        {
            if (first.SequenceEqual("@revoked"u8))
            {
                kind = LineKind.Revoked;
            }
            else if (first.SequenceEqual("@cert-authority"u8))
            {
                kind = LineKind.Authority;
            }
            else if (
                Ascii.EqualsIgnoreCase(first, "@revoked"u8)
                || Ascii.EqualsIgnoreCase(first, _shortMarker)
            )
            {
                (kind, isMisspelled) = (LineKind.Revoked, true);
            }
            else if (
                first.Length > _shortMarker.Length
                && Ascii.EqualsIgnoreCase(first[.._shortMarker.Length], _shortMarker)
            )
            {
                // The marker can run into the names, so nothing shows whom it means.
                return new KnownHostsLine(LineKind.Revoked, null, EveryHost: false)
                {
                    IsMisspelled = true,
                };
            }
            else
            {
                problem = LineProblem.UnknownMarker;
                return null;
            }
            first = NextField(ref rest);
        }
        hashed = KnownHostsName.IsHashed(first);
        var revokes = kind == LineKind.Revoked;
        var match = name.Match(first, anyPort: revokes, ref steps);
        if (match == NameMatch.Unreadable && !revokes)
        {
            problem = LineProblem.UnreadableName;
        }
        if (
            match == NameMatch.No
            && kind == LineKind.Authority
            && name.IsNamedOnAnyPort(first, ref steps)
        )
        {
            // A damaged one says nothing about this port.
            var elsewhere = KnownKey.Read(NextField(ref rest), NextField(ref rest));
            return elsewhere is null
                ? null
                : new KnownHostsLine(LineKind.AuthorityElsewhere, elsewhere, EveryHost: false);
        }
        if (match != NameMatch.Yes)
        {
            return match == NameMatch.Unreadable && revokes
                ? new KnownHostsLine(kind, null, EveryHost: false)
                : null;
        }
        var type = NextField(ref rest);
        var key = NextField(ref rest);
        var known =
            isMisspelled ? null
            : revokes ? KnownKey.ReadRevoked(type, key)
            : KnownKey.Read(type, key);
        if (revokes && known is { IsOfKnownType: false })
        {
            problem = LineProblem.UnknownKeyType;
        }
        return new KnownHostsLine(kind, known, first.SequenceEqual("*"u8))
        {
            IsMisspelled = isMisspelled,
        };
    }

    /// <summary>Takes the next field; blanks and tabs separate them.</summary>
    private static ReadOnlySpan<byte> NextField(ref ReadOnlySpan<byte> rest)
    {
        rest = rest.TrimStart(" \t"u8);
        var end = rest.IndexOfAny((byte)' ', (byte)'\t');
        var field = end < 0 ? rest : rest[..end];
        rest = rest[field.Length..];
        return field;
    }
}
