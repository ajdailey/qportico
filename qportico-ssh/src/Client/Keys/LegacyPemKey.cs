using System.Formats.Asn1;
using System.Security.Cryptography;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// A PEM file with OpenSSL's own encryption, which a <c>DEK-Info</c> line names. The key is one run of MD5
/// over the passphrase, so the file protects it badly. See <see cref="PemCipher"/>.
/// </summary>
internal sealed class LegacyPemKey : LockedKey
{
    private const int _saltSize = 8;

    private readonly string _label;
    private readonly PemCipher _cipher;
    private readonly byte[] _vector;
    private readonly byte[] _data;

    private LegacyPemKey(string label, PemCipher cipher, byte[] vector, byte[] data) =>
        (_label, _cipher, _vector, _data) = (label, cipher, vector, data);

    private static readonly LegacyCipher[] _ciphers =
    [
        new("AES-128-CBC", new(PemEngine.Aes, 16)),
        new("AES-192-CBC", new(PemEngine.Aes, 24)),
        new("AES-256-CBC", new(PemEngine.Aes, 32)),
        new("DES-EDE3-CBC", new(PemEngine.TripleDes, 24)),
        new("DES-CBC", new(PemEngine.Des, 8)),
    ];

    /// <summary>Reads a file; see <see cref="KeyReader.Read"/>.</summary>
    internal static LegacyPemKey Read(KeyText text)
    {
        const string name = "DEK-Info:";
        var rest = text.Block.Span;
        var start = rest.IndexOf(name);
        rest = start < 0 ? [] : rest[(start + name.Length)..];
        rest = rest[..Math.Max(rest.IndexOf('\n'), 0)];
        var comma = rest.IndexOf(',');
        var cipherName = comma is < 0 or > 40 ? "" : rest[..comma].Trim().ToString();
        var cipher = Array.Find(_ciphers, each => each.Name == cipherName)?.Cipher
            ?? throw new NotSupportedException("Its encryption is not supported.");
        var digits = rest[(comma + 1)..].Trim();
        var vector = new byte[cipher.BlockSize];
        if (
            digits.Length != 2 * vector.Length
            || Convert.FromHexString(digits, vector, out _, out _)
                != System.Buffers.OperationStatus.Done
        )
        {
            throw new InvalidDataException("Its text is damaged.");
        }
        using var data = text.Decode();
        return cipher.Takes(data.Length)
            ? new LegacyPemKey(text.Label, cipher, vector, data.Span.ToArray())
            : throw new InvalidDataException("Its data is damaged.");
    }

    /// <summary>As far as the first line tells, which is not encrypted.</summary>
    internal override bool CanBe(PublicKey key) =>
        _label == PemKey.Rsa ? key.Rsa is not null : key.Curve is not null;

    protected override PrivateKey Open(
        Secret passphrase,
        Workers? workers,
        CancellationToken cancel
    )
    {
        using var key = DeriveKey(passphrase);
        try
        {
            return _cipher.Read(key.Span, _vector, _data, data => PemKey.ReadOld(_label, data));
        }
        catch (Exception e)
            when (e
                    is AsnContentException
                        or InvalidDataException
                        or Wire.ProtocolException
                        and not ShortKeyException
            )
        {
            // The cipher is known, so what fails here is the padding or the decrypted data.
            throw new WrongPassphraseException();
        }
    }

    /// <summary>MD5 over the hash before, the passphrase and the salt, until the key is long enough.</summary>
    private Secret DeriveKey(Secret passphrase)
    {
        const int size = MD5.HashSizeInBytes;
        using var input = new Secret(size + passphrase.Length + _saltSize);
        passphrase.Span.CopyTo(input.Span[size..]);
        _vector.AsSpan(0, _saltSize).CopyTo(input.Span[^_saltSize..]);
        using var hashes = new Secret(2 * size);
        for (var i = 0; i < 2; i++)
        {
#pragma warning disable CA5351 // The file format prescribes it.
            // The first hash has none before it.
            MD5.HashData(input.Span[(i == 0 ? size : 0)..], hashes.Span[(i * size)..]);
#pragma warning restore CA5351
            hashes.Span.Slice(i * size, size).CopyTo(input.Span);
        }
        return new Secret(hashes.Span[.._cipher.KeySize]);
    }

    /// <param name="Name">The name in the file.</param>
    /// <param name="Cipher">The cipher.</param>
    private sealed record LegacyCipher(string Name, PemCipher Cipher);
}
