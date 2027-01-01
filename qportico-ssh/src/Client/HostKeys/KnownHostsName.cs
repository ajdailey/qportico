using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>Whether the names of a line take a host.</summary>
internal enum NameMatch
{
    No,
    Yes,

    /// <summary>The names are damaged, so they could be anyone's.</summary>
    Unreadable,
}

/// <summary>
/// A host as known-hosts files name it: <c>name</c> on port 22, <c>[name]:port</c> on any other. A name that the
/// user gave its key stands without a port.
/// </summary>
internal sealed class KnownHostsName
{
    private const string _hashMark = "|1|";

    /// <summary>What would start another field, name or line, a pattern or a port.</summary>
    private static readonly SearchValues<char> _marks = SearchValues.Create(",*?!|@#[]");

    /// <summary>The most characters of the name in a log line.</summary>
    private const int _longestShown = 300;

    private readonly string _text;
    private readonly byte[] _name;

    /// <summary>The name without the port, which certificates have.</summary>
    private readonly byte[] _plain;

    /// <summary>What else a line can name that revokes a key: the host on any port, and the real one.</summary>
    private readonly byte[][] _others;

    private readonly string? _real;

    /// <summary>Makes the name.</summary>
    /// <param name="host">The host, as the user named it.</param>
    /// <param name="port">Its port.</param>
    /// <param name="alias">The name that the user gave its key; null for the host itself.</param>
    internal KnownHostsName(string host, int port, string? alias = null)
    {
        var full =
            port == SshTarget.DefaultPort
                ? host
                : $"[{host}]:{port.ToString(CultureInfo.InvariantCulture)}";
        _text = alias ?? full;
        _real = alias is null ? null : full;
        string[] others = alias is null ? [host] : [full, host];
        _others = [.. others.Where(name => name != _text).Distinct().Select(ToLower)];
        host = alias ?? host;
        _name = ToLower(_text);
        _plain = ToLower(host);
        CanBeWritten =
            host.Length > 0
            && !host.Any(char.IsWhiteSpace)
            && !host.AsSpan().ContainsAny(_marks)
            && HostText.Clean(host, new(host.Length, Replacement: '_')) == host;
    }

    /// <summary>
    /// False when the name would mean something else in the file, or shows as another one.
    /// </summary>
    internal bool CanBeWritten { get; }

    /// <summary>Whether a field of names has the form of a hashed one.</summary>
    internal static bool IsHashed(ReadOnlySpan<byte> names) => names.StartsWith("|1|"u8);

    /// <summary>Compares with the names of a line.</summary>
    /// <param name="names">Patterns, or one hashed name.</param>
    /// <param name="anyPort">
    /// Whether the name without the port and the real one count too, as they do for a revoked key.
    /// </param>
    /// <param name="steps">Grows by the comparisons made.</param>
    internal NameMatch Match(ReadOnlySpan<byte> names, bool anyPort, ref long steps)
    {
        if (names.IsEmpty)
        {
            return NameMatch.Unreadable;
        }
        if (names[0] == '|')
        {
            return MatchHash(names, anyPort);
        }
        var matches =
            HostPattern.MatchesList(names, _name, ref steps)
            || (anyPort && MatchesOther(names, ref steps));
        return matches ? NameMatch.Yes : NameMatch.No;
    }

    /// <summary>
    /// Whether the names of a line take the host on some port. The lone pattern <c>*</c> does not count: it says
    /// nothing about this host. A hashed name shows no other port than 22.
    /// </summary>
    /// <param name="names">Patterns, or one hashed name.</param>
    /// <param name="steps">Grows by the comparisons made.</param>
    internal bool IsNamedOnAnyPort(ReadOnlySpan<byte> names, ref long steps)
    {
        if (IsHashed(names))
        {
            return MatchHash(names, anyPort: true) == NameMatch.Yes;
        }
        var found = false;
        foreach (var range in names.Split((byte)','))
        {
            var pattern = names[range];
            var excludes = pattern.StartsWith("!"u8);
            pattern = WithoutPort(excludes ? pattern[1..] : pattern);
            if (!HostPattern.Matches(pattern, _plain, ref steps))
            {
                continue;
            }
            if (excludes)
            {
                return false;
            }
            found |= !pattern.SequenceEqual("*"u8);
        }
        return found;
    }

    /// <summary>Takes the name out of <c>[name]:port</c>.</summary>
    private static ReadOnlySpan<byte> WithoutPort(ReadOnlySpan<byte> pattern)
    {
        var end = pattern.LastIndexOf("]:"u8);
        return pattern.StartsWith("["u8) && end > 0 ? pattern[1..end] : pattern;
    }

    /// <summary>Whether a name in a certificate takes the host. It has no port, and can be a pattern.</summary>
    /// <param name="principal">The name, as the certificate has it.</param>
    /// <param name="steps">Grows by the comparisons made.</param>
    internal bool IsNamedBy(ReadOnlySpan<byte> principal, ref long steps) =>
        HostPattern.Matches(principal, _plain, ref steps)
        // A comparison that was given up says nothing.
        && steps <= HostPattern.MostSteps;

    /// <summary>The name for a new line.</summary>
    /// <param name="hashed">Whether to hide it as OpenSSH does with <c>HashKnownHosts</c>.</param>
    internal string Write(bool hashed)
    {
        if (!hashed)
        {
            return Encoding.UTF8.GetString(_name);
        }
        var salt = RandomNumberGenerator.GetBytes(HMACSHA1.HashSizeInBytes);
        return $"{_hashMark}{Convert.ToBase64String(salt)}|{Convert.ToBase64String(Hash(salt, _name))}";
    }

    /// <summary>Returns the name for a log line.</summary>
    public override string ToString() =>
        HostText.Clean(
            _real is null ? _text : $"{_text} ({_real})",
            new(_longestShown, Replacement: '_')
        );

    private bool MatchesOther(ReadOnlySpan<byte> names, ref long steps)
    {
        foreach (var other in _others)
        {
            if (HostPattern.MatchesList(names, other, ref steps))
            {
                return true;
            }
        }
        return false;
    }

    private NameMatch MatchHash(ReadOnlySpan<byte> names, bool anyPort)
    {
        Span<byte> salt = stackalloc byte[HMACSHA1.HashSizeInBytes];
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        if (!IsHashed(names))
        {
            return NameMatch.Unreadable;
        }
        names = names[_hashMark.Length..];
        var middle = names.IndexOf((byte)'|');
        if (middle < 0 || !Decode(names[..middle], salt) || !Decode(names[(middle + 1)..], hash))
        {
            return NameMatch.Unreadable;
        }
        var matches = CryptographicOperations.FixedTimeEquals(Hash(salt, _name), hash);
        foreach (var other in anyPort ? _others : [])
        {
            matches |= CryptographicOperations.FixedTimeEquals(Hash(salt, other), hash);
        }
        return matches ? NameMatch.Yes : NameMatch.No;
    }

    private static bool Decode(ReadOnlySpan<byte> text, Span<byte> value) =>
        text.Length == Base64.GetMaxEncodedToUtf8Length(value.Length)
        && Base64.DecodeFromUtf8(text, value, out _, out var written) == OperationStatus.Done
        && written == value.Length;

#pragma warning disable CA5350 // The file format prescribes it; it only hides names.
    private static byte[] Hash(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> name) =>
        HMACSHA1.HashData(salt, name);
#pragma warning restore CA5350

    private static byte[] ToLower(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        foreach (ref var letter in bytes.AsSpan())
        {
            letter = HostPattern.Lower(letter);
        }
        return bytes;
    }
}
