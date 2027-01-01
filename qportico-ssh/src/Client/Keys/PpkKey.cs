using System.Globalization;
using System.Text;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// PuTTY's key format in the versions 2 and 3, from the appendix "PPK file format" of its manual. The
/// passphrase protects the public key and the comment too, by a MAC over the whole content.
/// </summary>
internal sealed class PpkKey : LockedKey
{
    /// <summary>What every version of the format starts with.</summary>
    internal const string Label = "PuTTY-User-Key-File-";

    private const string _none = "none";

    private readonly PublicKey _publicKey;
    private readonly string _encryption;
    private readonly byte[] _comment;
    private readonly PpkDerivation _derivation;
    private readonly byte[] _data;
    private readonly byte[] _mac;

    private PpkKey(
        PublicKey publicKey,
        string encryption,
        byte[] comment,
        PpkDerivation derivation,
        byte[] data,
        byte[] mac
    )
    {
        (_publicKey, _encryption, _comment) = (publicKey, encryption, comment);
        (_derivation, _data, _mac) = (derivation, data, mac);
    }

    internal override PublicKey PublicKey => _publicKey;

    /// <summary>Reads a file; see <see cref="KeyReader.Read"/>.</summary>
    internal static KeyContent Read(KeyText text)
    {
        var lines = new PpkLines(text.Block.Span);
        var version = lines.TakeVersion(Label, out var algorithm);
        if (version is not (2 or 3))
        {
            throw new NotSupportedException("Its version of PuTTY's format is not supported.");
        }
        var encryption = lines.Take("Encryption").ToString();
        var isEncrypted = encryption != _none;
        if (isEncrypted && encryption != KeyFileCipher.Putty.Name)
        {
            throw new NotSupportedException("Its encryption is not supported.");
        }
        var comment = Encoding.Latin1.GetBytes(lines.Take("Comment").ToString());
        using var publicData = lines.TakeData("Public-Lines");
        var publicKey = PublicKey.Parse(publicData.Span);
        if (!algorithm.SequenceEqual(publicKey.Type))
        {
            throw Damaged();
        }
        var derivation =
            version == 3 && isEncrypted
                ? PpkDerivation.Read(ref lines)
                : new PpkDerivation(version);
        using var data = lines.TakeData("Private-Lines");
        var mac = lines.TakeHex("Private-MAC", derivation.MacSize);
        lines.End();

        if (isEncrypted)
        {
            // A file cut in the middle has to show before the user is asked.
            if (data.Length == 0 || data.Length % KeyFileCipher.Putty.BlockSize != 0)
            {
                throw Damaged();
            }
            return new(
                null,
                new PpkKey(publicKey, encryption, comment, derivation, data.Span.ToArray(), mac)
            );
        }
        using var macKey = derivation.PlainMacKey();
        if (!derivation.IsMac(mac, macKey.Span, publicKey, encryption, comment, data.Span))
        {
            throw Damaged();
        }
#pragma warning disable CA2000 // Whoever reads the file owns the key.
        var key = ReadKey(data.Span, publicKey);
#pragma warning restore CA2000
        return new(key, null);
    }

    protected override PrivateKey Open(
        Secret passphrase,
        Workers? workers,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        using var material = _derivation.Derive(passphrase, workers, cancel);
        cancel.ThrowIfCancellationRequested();
        var cipher = KeyFileCipher.Putty;
        using var data = new Secret(_data);
        cipher.Decrypt(material.Span, data.Span, default);
        var macKey = material.Span[(cipher.KeySize + cipher.VectorSize)..];
        return _derivation.IsMac(_mac, macKey, _publicKey, _encryption, _comment, data.Span)
            ? ReadKey(data.Span, _publicKey)
            : throw new WrongPassphraseException();
    }

    /// <summary>Reads the private numbers. Random padding can follow them.</summary>
    private static PrivateKey ReadKey(ReadOnlySpan<byte> data, PublicKey publicKey)
    {
        var reader = new WireReader(data);
        if (publicKey.Rsa is null && publicKey.Curve is null)
        {
            return ReadEd25519(reader.ReadString(), publicKey);
        }
        if (publicKey.Curve is { } curve)
        {
            return Check(EcdsaPrivateKey.Create(curve, reader.ReadNumber()), publicKey)
                ?? throw Mismatch();
        }
        var (modulus, exponent) = (publicKey.Rsa!.Value.Modulus, publicKey.Rsa.Value.Exponent);
        var d = reader.ReadNumber();
        var p = reader.ReadNumber();
        var q = reader.ReadNumber();
        return RsaPrivateKey.Create(modulus, exponent, d, p, q, reader.ReadNumber());
    }

    /// <summary>
    /// The manual calls the value an <c>mpint</c>. <c>puttygen</c> writes the 32 bytes of RFC 8032 as they are.
    /// </summary>
    private static PrivateKey ReadEd25519(ReadOnlySpan<byte> seed, PublicKey publicKey) =>
        seed.Length == Ed25519PrivateKey.SeedSize
            ? Check(Ed25519PrivateKey.Create(seed), publicKey) ?? throw Mismatch()
            : throw Damaged();

    /// <summary>Returns the key when it belongs to a public key; otherwise clears it.</summary>
    private static PrivateKey? Check(PrivateKey key, PublicKey publicKey)
    {
        if (key.PublicKey.Blob.Span.SequenceEqual(publicKey.Blob.Span))
        {
            return key;
        }
        key.Dispose();
        return null;
    }

    private static InvalidDataException Damaged() => new("Its data is damaged.");

    private static InvalidDataException Mismatch() =>
        new("Its public key belongs to another private key. The file is damaged or was altered.");
}

/// <summary>Takes the lines of a <c>.ppk</c> file in their fixed order.</summary>
internal ref struct PpkLines(ReadOnlySpan<char> text)
{
    private ReadOnlySpan<char> _rest = text;

    /// <summary>Takes the first line: the version in the name of the field, and the key type.</summary>
    internal int TakeVersion(string label, out ReadOnlySpan<char> algorithm)
    {
        var line = TakeLine()[label.Length..];
        var colon = line.IndexOf(": ");
        if (colon < 0)
        {
            throw Damaged();
        }
        algorithm = line[(colon + 2)..];
        return (int)Number(line[..colon]);
    }

    /// <summary>Takes a line and returns what follows the field's name.</summary>
    internal ReadOnlySpan<char> Take(string field)
    {
        var line = TakeLine();
        return line.StartsWith(field) && line[field.Length..].StartsWith(": ")
            ? line[(field.Length + 2)..]
            : throw Damaged();
    }

    /// <summary>Takes a number of at most 10 digits.</summary>
    internal long TakeNumber(string field) => Number(Take(field));

    /// <summary>Takes a count of lines, and that many lines of Base64. The caller disposes the data.</summary>
    internal Secret TakeData(string field)
    {
        var count = TakeNumber(field);
        var start = _rest;
        // Ends at the end of the text at the latest, whatever the count is.
        for (var i = 0L; i < count; i++)
        {
            TakeLine();
        }
        return KeyText.Decode(start[..^_rest.Length]);
    }

    internal byte[] TakeHex(string field, int length)
    {
        var value = new byte[length];
        return
            Convert.FromHexString(Take(field), value, out var used, out var written)
                == System.Buffers.OperationStatus.Done
            && used == 2 * length
            && written == length
            ? value
            : throw Damaged();
    }

    /// <summary>Takes hexadecimal digits up to a length.</summary>
    internal byte[] TakeSalt(string field)
    {
        var digits = Take(field);
        var length = digits.Length / 2;
        if (length is < DerivationLimits.LeastSalt or > DerivationLimits.MostSalt)
        {
            throw Damaged();
        }
        var value = new byte[length];
        return
            Convert.FromHexString(digits, value, out var used, out _)
                == System.Buffers.OperationStatus.Done
            && used == digits.Length
            ? value
            : throw Damaged();
    }

    /// <summary>Requires that only line ends are left.</summary>
    internal readonly void End()
    {
        if (!_rest.Trim("\r\n").IsEmpty)
        {
            throw Damaged();
        }
    }

    /// <summary>Lines end in LF, CR and LF, or CR alone.</summary>
    private ReadOnlySpan<char> TakeLine()
    {
        if (_rest.IsEmpty)
        {
            throw Damaged();
        }
        var end = _rest.IndexOfAny('\r', '\n');
        if (end < 0)
        {
            var last = _rest;
            _rest = [];
            return last;
        }
        var line = _rest[..end];
        _rest = _rest[(end + (_rest[end..].StartsWith("\r\n") ? 2 : 1))..];
        return line;
    }

    private static long Number(ReadOnlySpan<char> digits) =>
        digits.Length <= 10
        && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw Damaged();

    private static InvalidDataException Damaged() => new("Its text is damaged.");
}
