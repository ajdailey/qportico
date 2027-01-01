using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// OpenSSH's own key format (<c>PROTOCOL.key</c>). The public key is in the clear and the passphrase does
/// not protect it, so it counts only once the private key has given the same one.
/// </summary>
internal sealed class OpenSshKey : LockedKey
{
    internal const string Label = "OPENSSH PRIVATE KEY";

    private const string _none = "none";

    private readonly PublicKey _publicKey;
    private readonly KeyFileCipher _cipher;
    private readonly byte[] _salt;
    private readonly int _rounds;
    private readonly byte[] _data;
    private readonly byte[] _tag;

    private OpenSshKey(
        PublicKey publicKey,
        KeyFileCipher cipher,
        (byte[] Salt, int Rounds) derivation,
        byte[] data,
        byte[] tag
    )
    {
        (_publicKey, _cipher, _data, _tag) = (publicKey, cipher, data, tag);
        (_salt, _rounds) = derivation;
    }

    internal override PublicKey PublicKey => _publicKey;

    private static ReadOnlySpan<byte> Magic => "openssh-key-v1\0"u8;

    /// <summary>Reads a file; see <see cref="KeyReader.Read"/>.</summary>
    internal static KeyContent Read(KeyText text)
    {
        using var file = text.Decode();
        if (!file.Span.StartsWith(Magic))
        {
            throw new InvalidDataException("It is not in the OpenSSH format.");
        }
        var reader = new WireReader(file.Span[Magic.Length..]);
        var cipherName = reader.ReadName();
        var derivationName = reader.ReadName();
        var options = reader.ReadString();
        if (reader.ReadUInt32() != 1)
        {
            throw new NotSupportedException("It does not hold exactly one key.");
        }
        var publicKey = PublicKey.Parse(reader.ReadString());
        var data = reader.ReadString(KeyText.LargestFile);
        if (cipherName == _none && derivationName == _none)
        {
            reader.End();
#pragma warning disable CA2000 // Whoever reads the file owns the key.
            var key = ReadKey(data, blockSize: 8, publicKey) ?? throw Damaged();
#pragma warning restore CA2000
            return new(key, null);
        }
        var cipher = KeyFileCipher.Find(cipherName);
        if (derivationName != "bcrypt")
        {
            throw new NotSupportedException("Its key derivation is not supported.");
        }
        var derivation = ReadOptions(options);
        var tag = reader.ReadBytes(cipher.TagSize);
        reader.End();
        return data.IsEmpty || data.Length % cipher.BlockSize != 0
            ? throw Damaged()
            : new(
                null,
                new OpenSshKey(publicKey, cipher, derivation, data.ToArray(), tag.ToArray())
            );
    }

    protected override PrivateKey Open(
        Secret passphrase,
        Workers? workers,
        CancellationToken cancel
    )
    {
        if (passphrase.Length == 0)
        {
            // The derivation has no result for it.
            throw new WrongPassphraseException();
        }
        using var material = BcryptPbkdf.Derive(
            passphrase.Span,
            _salt,
            _rounds,
            _cipher.KeySize + _cipher.VectorSize,
            cancel
        );
        using var data = new Secret(_data);
        return _cipher.Decrypt(material.Span, data.Span, _tag)
            ? ReadKey(data.Span, _cipher.BlockSize, _publicKey)
                ?? throw new WrongPassphraseException()
            : throw new WrongPassphraseException();
    }

    private static (byte[] Salt, int Rounds) ReadOptions(ReadOnlySpan<byte> options)
    {
        var reader = new WireReader(options);
        var salt = reader.ReadString();
        var rounds = reader.ReadUInt32();
        reader.End();
        DerivationLimits.Check("bcrypt rounds", rounds, DerivationLimits.BcryptRounds);
        return salt.Length is < DerivationLimits.LeastSalt or > DerivationLimits.MostSalt
            ? throw Damaged()
            : (salt.ToArray(), (int)rounds);
    }

    /// <summary>
    /// Reads the decrypted part: a number written twice, the key, a comment, and the bytes 1, 2, 3 up to
    /// the end of a block.
    /// </summary>
    /// <returns>Null when the two numbers differ, as they do after a wrong passphrase.</returns>
    private static PrivateKey? ReadKey(ReadOnlySpan<byte> data, int blockSize, PublicKey publicKey)
    {
        var reader = new WireReader(data);
        if (reader.ReadUInt32() != reader.ReadUInt32())
        {
            return null;
        }
        if (reader.ReadName() != publicKey.Type)
        {
            throw Mismatch();
        }
        var key = ReadNumbers(ref reader, publicKey);
        try
        {
            reader.ReadString(KeyText.LargestFile);
            var padding = reader.ReadRest();
            for (var i = 0; i < padding.Length; i++)
            {
                if (padding[i] != i + 1 || padding.Length >= blockSize)
                {
                    throw Damaged();
                }
            }
            return key.PublicKey.Blob.Span.SequenceEqual(publicKey.Blob.Span)
                ? key
                : throw Mismatch();
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static PrivateKey ReadNumbers(ref WireReader reader, PublicKey publicKey)
    {
        if (publicKey.Rsa is not null)
        {
            var modulus = reader.ReadNumber();
            var exponent = reader.ReadNumber();
            var d = reader.ReadNumber();
            var inverseQ = reader.ReadNumber();
            var p = reader.ReadNumber();
            var q = reader.ReadNumber();
            return RsaPrivateKey.Create(modulus, exponent, d, p, q, inverseQ);
        }
        if (publicKey.Curve is { } curve)
        {
            Require(reader.ReadName() == curve.Name);
            Require(reader.ReadString().SequenceEqual(NistCurve.Encode(publicKey.Ecdsa.Q)));
            return EcdsaPrivateKey.Create(curve, reader.ReadNumber());
        }
        Require(reader.ReadString().SequenceEqual(publicKey.Ed25519Point));
        // The seed, then the public key once more.
        var both = reader.ReadString();
        Require(both.Length == 2 * Ed25519PrivateKey.SeedSize);
        Require(both[Ed25519PrivateKey.SeedSize..].SequenceEqual(publicKey.Ed25519Point));
        return Ed25519PrivateKey.Create(both[..Ed25519PrivateKey.SeedSize]);
    }

    /// <summary>Requires that each copy of the public key in the private part is the one in the clear.</summary>
    private static void Require(bool isSame)
    {
        if (!isSame)
        {
            throw Mismatch();
        }
    }

    private static InvalidDataException Damaged() => new("Its data is damaged.");

    private static InvalidDataException Mismatch() =>
        new("Its public key belongs to another private key. The file is damaged or was altered.");
}
