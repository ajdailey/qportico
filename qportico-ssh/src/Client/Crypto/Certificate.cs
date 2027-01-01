using System.Globalization;
using System.Text;
using QPortico.Core.Util;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>What a certificate is for.</summary>
internal enum CertificateRole : uint
{
    User = 1,
    Host = 2,
}

/// <summary>
/// A certificate in the OpenSSH format (draft-ietf-sshm-cert). One that exists is whole and within the bounds,
/// and nothing more: its signature is not verified, so nothing in it counts yet.
/// </summary>
internal sealed class Certificate
{
    internal const int MostPrincipals = 256;

    internal const int LongestPrincipal = 1_024;

    /// <summary>The most critical options, and the most extensions.</summary>
    internal const int MostOptions = 64;

    private const int _leastNonce = 16;

    /// <summary>The most characters of an identifier or option in the log.</summary>
    private const int _longestShown = 100;

    private const int _mostShown = 5;

    private const string _suffix = "-cert-v01@openssh.com";

    /// <summary>
    /// Ends the names of the keys on a security token. Their certificates have <see cref="_suffix"/> in its place.
    /// </summary>
    private const string _tokenSuffix = "@openssh.com";

    /// <summary>The types that can be certified, with the number of values in the key.</summary>
    private static readonly Dictionary<string, int> _keyTypes = new()
    {
        [PublicKey.Ed25519Type] = 1,
        [PublicKey.EcdsaType(NistCurve.P256)] = 2,
        [PublicKey.EcdsaType(NistCurve.P384)] = 2,
        [PublicKey.EcdsaType(NistCurve.P521)] = 2,
        [PublicKey.RsaType] = 2,
        ["sk-ssh-ed25519@openssh.com"] = 2,
        ["sk-ecdsa-sha2-nistp256@openssh.com"] = 3,
    };

    private readonly ulong _validAfter;
    private readonly ulong _validBefore;

    /// <summary>Reads the fields behind the key.</summary>
    private Certificate(
        ref WireReader reader,
        ReadOnlySpan<byte> blob,
        string keyType,
        PublicKey? key,
        ReadOnlySpan<byte> keyBlob
    )
    {
        Blob = blob.ToArray();
        KeyType = keyType;
        Key = key;
        KeyBlob = keyBlob.ToArray();
        Serial = reader.ReadUInt64();
        Role = (CertificateRole)reader.ReadUInt32();
        Identifier = Shown(reader.ReadString(), WireLimits.Text);
        Principals = ReadPrincipals(reader.ReadString());
        _validAfter = reader.ReadUInt64();
        _validBefore = reader.ReadUInt64();
        CriticalOptions = ReadOptions(reader.ReadString());
        ReadOptions(reader.ReadString()); // Extensions, which only a host reads.
        reader.ReadString(); // Reserved.
        Authority = reader.ReadString(WireLimits.PublicKey).ToArray();
        AuthorityType = new WireReader(Authority.Span).ReadName();
        if (IsName(AuthorityType))
        {
            throw new ProtocolException("The authority of a certificate is a certificate itself.");
        }
        Signed = Blob[..(blob.Length - reader.Remaining)];
        Signature = reader.ReadString(WireLimits.Signature).ToArray();
        reader.End();
    }

    /// <summary>The certificate as it was sent.</summary>
    internal ReadOnlyMemory<byte> Blob { get; }

    /// <summary>The SSH name of the certified key's type.</summary>
    internal string KeyType { get; }

    /// <summary>The certified key; null for one on a security token, which we cannot verify with.</summary>
    internal PublicKey? Key { get; }

    /// <summary>The certified key in its own encoding.</summary>
    internal ReadOnlyMemory<byte> KeyBlob { get; }

    internal ulong Serial { get; }

    internal CertificateRole Role { get; }

    /// <summary>The name the authority gave it, cleaned and cut.</summary>
    internal string Identifier { get; }

    /// <summary>The names it is for, as they were sent. An empty list is for nobody.</summary>
    internal IReadOnlyList<ReadOnlyMemory<byte>> Principals { get; }

    /// <summary>The names of the options that a reader must know, cleaned and cut.</summary>
    internal IReadOnlyList<string> CriticalOptions { get; }

    /// <summary>The key of the authority, of any type but never a certificate.</summary>
    internal ReadOnlyMemory<byte> Authority { get; }

    internal string AuthorityType { get; }

    internal string AuthorityFingerprint => PublicKey.FingerprintOf(Authority.Span);

    /// <summary>What <see cref="Signature"/> covers.</summary>
    internal ReadOnlyMemory<byte> Signed { get; }

    internal ReadOnlyMemory<byte> Signature { get; }

    /// <summary>The first moment it is not valid any more; null when it has no end.</summary>
    internal DateTimeOffset? ValidUntil =>
        _validBefore == ulong.MaxValue
            ? null
            : DateTimeOffset.FromUnixTimeSeconds(
                (long)Math.Min(_validBefore, (ulong)DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            );

    /// <summary>The first names it is for, in quotation marks for a log line.</summary>
    internal string ShownPrincipals =>
        List(
            Principals.Take(_mostShown).Select(name => Shown(name.Span, _longestShown)),
            Principals.Count
        );

    /// <summary>The first critical options, in quotation marks for a log line.</summary>
    internal string ShownOptions => List(CriticalOptions.Take(_mostShown), CriticalOptions.Count);

    /// <summary>
    /// Whether a name is that of a certificate, also of a type we do not use and in the form without a vendor.
    /// </summary>
    internal static bool IsName(string name) =>
        name.EndsWith(_suffix, StringComparison.Ordinal)
        || name.EndsWith("-cert", StringComparison.Ordinal);

    /// <summary>The certificate's name for a key type or a signature algorithm.</summary>
    internal static string NameFor(string plain) =>
        (
            plain.EndsWith(_tokenSuffix, StringComparison.Ordinal)
                ? plain[..^_tokenSuffix.Length]
                : plain
        ) + _suffix;

    /// <summary>The key type or signature algorithm behind a certificate's name; a plain name as it is.</summary>
    internal static string PlainName(string name)
    {
        if (!name.EndsWith(_suffix, StringComparison.Ordinal))
        {
            return name;
        }
        var plain = name[..^_suffix.Length];
        return _keyTypes.ContainsKey(plain + _tokenSuffix) ? plain + _tokenSuffix : plain;
    }

    /// <summary>Reads a certificate and checks its form.</summary>
    /// <param name="blob">The SSH encoding.</param>
    /// <param name="leastRsaBits">The least size of a certified RSA key.</param>
    /// <exception cref="ShortKeyException">An RSA key is shorter than that.</exception>
    /// <exception cref="ProtocolException">It is damaged, over a bound, or of a type we do not use.</exception>
    internal static Certificate Parse(
        ReadOnlySpan<byte> blob,
        int leastRsaBits = PublicKey.LeastRsaBits
    )
    {
        if (blob.Length > WireLimits.Certificate)
        {
            throw new ProtocolException($"A certificate has {blob.Length} bytes.");
        }
        var reader = new WireReader(blob);
        var type = reader.ReadName();
        var keyType = PlainName(type);
        if (keyType == type || !_keyTypes.TryGetValue(keyType, out var values))
        {
            throw new UnknownKeyTypeException(type);
        }
        if (reader.ReadString().Length < _leastNonce)
        {
            throw new ProtocolException("The random part of a certificate is too short.");
        }
        var start = blob.Length - reader.Remaining;
        for (var i = 0; i < values; i++)
        {
            reader.ReadString();
        }
        var fields = blob[start..(blob.Length - reader.Remaining)];
        if (fields.Length > WireLimits.PublicKey)
        {
            throw new ProtocolException($"The key in a certificate has {fields.Length} bytes.");
        }
        var name = Encoding.ASCII.GetBytes(keyType);
        var keyBlob = new byte[sizeof(uint) + name.Length + fields.Length];
        var writer = new WireWriter(keyBlob);
        writer.String(name);
        writer.Bytes(fields);
        var key = keyType.EndsWith(_tokenSuffix, StringComparison.Ordinal)
            ? null
            : PublicKey.Parse(keyBlob, leastRsaBits);
        return new Certificate(ref reader, blob, keyType, key, keyBlob);
    }

    /// <summary>Whether it is valid at a time.</summary>
    internal bool IsValidAt(DateTimeOffset time)
    {
        var seconds = (ulong)Math.Max(0, time.ToUnixTimeSeconds());
        // The largest end stands for none, and every time is below it.
        return _validAfter <= seconds && seconds < _validBefore;
    }

    /// <summary>
    /// Requires what a host would refuse anyway. The authority, the names and the options are the host's to judge.
    /// </summary>
    /// <exception cref="ProtocolException">It is for hosts, or not valid at that time.</exception>
    internal void RequireUser(DateTimeOffset now)
    {
        if (Role != CertificateRole.User)
        {
            throw new ProtocolException($"The certificate is not for users: {this}");
        }
        if (!IsValidAt(now))
        {
            throw new ProtocolException($"The certificate is not valid now: {this}");
        }
    }

    /// <summary>
    /// Names it in a log line. What someone else wrote comes last and in quotation marks, so that it cannot pass
    /// for ours.
    /// </summary>
    public override string ToString()
    {
        var end = ValidUntil is { } until
            ? until.ToString("u", CultureInfo.InvariantCulture)
            : "no end";
        return $"serial {Serial}, valid until {end}, name "
            + HostText.Quote(WireReader.CleanLine(Identifier, _longestShown));
    }

    private static List<ReadOnlyMemory<byte>> ReadPrincipals(ReadOnlySpan<byte> field)
    {
        var reader = new WireReader(field);
        var names = new List<ReadOnlyMemory<byte>>();
        while (reader.Remaining > 0)
        {
            if (names.Count == MostPrincipals)
            {
                throw new ProtocolException($"A certificate has over {MostPrincipals} names.");
            }
            names.Add(reader.ReadString(LongestPrincipal).ToArray());
        }
        return names;
    }

    /// <summary>Reads options or extensions, whose names must be in order and unique.</summary>
    private static List<string> ReadOptions(ReadOnlySpan<byte> field)
    {
        var reader = new WireReader(field);
        var names = new List<string>();
        string? last = null;
        while (reader.Remaining > 0)
        {
            if (names.Count == MostOptions)
            {
                throw new ProtocolException($"A certificate has over {MostOptions} options.");
            }
            var raw = reader.ReadString(WireLimits.Text);
            // Each byte is one character of the same value, so the order is that of the bytes.
            var name = Encoding.Latin1.GetString(raw);
            if (last is not null && string.CompareOrdinal(last, name) >= 0)
            {
                throw new ProtocolException("The options of a certificate are not in order.");
            }
            last = name;
            names.Add(Shown(raw, _longestShown));
            reader.ReadString(); // The value.
        }
        return names;
    }

    private static string Shown(ReadOnlySpan<byte> text, int keep) =>
        WireReader.CleanLine(WireReader.Clean(text, keep), keep);

    private static string List(IEnumerable<string> shown, int count) =>
        string.Join(", ", shown.Select(HostText.Quote))
        + (count > _mostShown ? $" and {count - _mostShown} more" : "");
}
