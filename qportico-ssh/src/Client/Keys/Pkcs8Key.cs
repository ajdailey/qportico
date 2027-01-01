using System.Formats.Asn1;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.Oiw;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// An encrypted PKCS #8 file: PBES2 with PBKDF2, or one of the older ways of PKCS #5 and PKCS #12.
/// We check the padding, because .NET reports a wrong passphrase and another key type as the same error.
/// The derivations are ours, as BouncyCastle's leave the passphrase in memory.
/// </summary>
internal sealed class Pkcs8Key : LockedKey
{
    private readonly PemCipher _cipher;
    private readonly byte[] _salt;
    private readonly int _iterations;

    /// <summary>For PBKDF2, which derives no vector: the file has it.</summary>
    private readonly (Pbkdf2 Function, byte[] Vector)? _modern;

    /// <summary>For the older ways.</summary>
    private readonly OlderDerivation? _older;

    private readonly byte[] _data;

    private Pkcs8Key(
        PemCipher cipher,
        byte[] salt,
        int iterations,
        (Pbkdf2 Function, byte[] Vector)? modern,
        OlderDerivation? older,
        byte[] data
    )
    {
        (_cipher, _salt, _iterations) = (cipher, salt, iterations);
        (_modern, _older, _data) = (modern, older, data);
        // Fails here, and not after the question.
        if (
            salt.Length is < DerivationLimits.LeastSalt or > DerivationLimits.MostSalt
            || (modern is { } known && known.Vector.Length != cipher.BlockSize)
        )
        {
            throw new InvalidDataException("Its key derivation is damaged.");
        }
        if (!cipher.Takes(data.Length))
        {
            throw new InvalidDataException("Its data is damaged.");
        }
    }

    /// <summary>Reads a file; see <see cref="KeyReader.Read"/>.</summary>
    internal static Pkcs8Key Read(KeyText text)
    {
        using var data = text.Decode();
        return Guard(() =>
        {
            var file = EncryptedPrivateKeyInfo.GetInstance(data.Array);
            return file.EncryptionAlgorithm.Algorithm.Equals(PkcsObjectIdentifiers.IdPbeS2)
                ? ReadModern(file)
                : ReadOlder(file);
        });
    }

    private static Pkcs8Key ReadModern(EncryptedPrivateKeyInfo file)
    {
        var modern = PbeS2Parameters.GetInstance(file.EncryptionAlgorithm.Parameters);
        if (!modern.KeyDerivationFunc.Algorithm.Equals(PkcsObjectIdentifiers.IdPbkdf2))
        {
            throw Unsupported();
        }
        var derivation = Pbkdf2Params.GetInstance(modern.KeyDerivationFunc.Parameters);
        CheckWork(derivation.IterationCountObject, DerivationLimits.Iterations);
        var scheme = modern.EncryptionScheme;
        var cipher = Cipher(scheme.Algorithm);
        if (derivation.KeyLengthObject?.HasValue(cipher.KeySize) == false)
        {
            throw new InvalidDataException("Its key derivation is damaged.");
        }
        return new Pkcs8Key(
            cipher,
            derivation.GetSalt(),
            derivation.IterationCountObject.IntValueExact,
            (Function(derivation), Asn1OctetString.GetInstance(scheme.Parameters).GetOctets()),
            null,
            file.GetEncryptedData()
        );
    }

    private static Pkcs8Key ReadOlder(EncryptedPrivateKeyInfo file)
    {
        var algorithm = file.EncryptionAlgorithm;
        var older = OlderDerivation.Find(algorithm.Algorithm) ?? throw Unsupported();
        var (salt, iterations) = Work(older, algorithm);
        CheckWork(iterations, DerivationLimits.OlderIterations);
        return new Pkcs8Key(
            older.Cipher,
            salt,
            iterations.IntValueExact,
            null,
            older,
            file.GetEncryptedData()
        );
    }

    protected override PrivateKey Open(
        Secret passphrase,
        Workers? workers,
        CancellationToken cancel
    )
    {
        if (_modern is { } modern)
        {
            using var key = modern.Function.Derive(
                passphrase,
                _salt,
                _iterations,
                _cipher.KeySize,
                cancel
            );
            return Decrypt(key.Span, modern.Vector);
        }
        try
        {
            return OpenOlder(passphrase, hasEnd: true, cancel);
        }
        catch (WrongPassphraseException) when (passphrase.Length == 0 && _older!.IsPkcs12)
        {
            // Programs do not agree on an empty passphrase: OpenSSL writes its end, others write nothing.
            return OpenOlder(passphrase, hasEnd: false, cancel);
        }
    }

    private PrivateKey OpenOlder(Secret passphrase, bool hasEnd, CancellationToken cancel)
    {
        using var both = _older!.Derive(passphrase, _salt, _iterations, hasEnd, cancel);
        return Decrypt(both.Span[.._cipher.KeySize], both.Span[_cipher.KeySize..]);
    }

    private PrivateKey Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> vector) =>
        _cipher.Read(key, vector, _data, data =>
        {
            string type;
            try
            {
                type = PemKey.KeyType(data);
            }
            catch (AsnContentException)
            {
                throw new WrongPassphraseException();
            }
            return PemKey.ReadPkcs8(data, type);
        });

    private static (byte[] Salt, DerInteger Iterations) Work(
        OlderDerivation older,
        AlgorithmIdentifier algorithm
    )
    {
        if (older.IsPkcs12)
        {
            var parameters = Pkcs12PbeParams.GetInstance(algorithm.Parameters);
            return (parameters.IV.GetOctets(), parameters.IterationsObject);
        }
        var values = PbeParameter.GetInstance(algorithm.Parameters);
        return (values.Salt.GetOctets(), values.IterationCountObject);
    }

    private static void CheckWork(DerInteger count, long limit) =>
        DerivationLimits.Check(
            "iterations",
                // A number that does not fit is far above the limit, or negative.
                count.TryGetLongValueExact(out var value)
                    ? value
                : count.Value.SignValue < 0 ? 0
                : long.MaxValue,
            limit
        );

    private static Pbkdf2 Function(Pbkdf2Params derivation) =>
        derivation.Prf.Algorithm.Equals(PkcsObjectIdentifiers.IdHmacWithSha1) ? Pbkdf2.Sha1
        : derivation.Prf.Algorithm.Equals(PkcsObjectIdentifiers.IdHmacWithSha224) ? Pbkdf2.Sha224
        : derivation.Prf.Algorithm.Equals(PkcsObjectIdentifiers.IdHmacWithSha256) ? Pbkdf2.Sha256
        : derivation.Prf.Algorithm.Equals(PkcsObjectIdentifiers.IdHmacWithSha384) ? Pbkdf2.Sha384
        : derivation.Prf.Algorithm.Equals(PkcsObjectIdentifiers.IdHmacWithSha512) ? Pbkdf2.Sha512
        : throw Unsupported();

    private static PemCipher Cipher(DerObjectIdentifier scheme) =>
        scheme.Equals(NistObjectIdentifiers.IdAes256Cbc) ? new(PemEngine.Aes, 32)
        : scheme.Equals(NistObjectIdentifiers.IdAes192Cbc) ? new(PemEngine.Aes, 24)
        : scheme.Equals(NistObjectIdentifiers.IdAes128Cbc) ? new(PemEngine.Aes, 16)
        : scheme.Equals(PkcsObjectIdentifiers.DesEde3Cbc) ? new(PemEngine.TripleDes, 24)
        : scheme.Equals(OiwObjectIdentifiers.DesCbc) ? new(PemEngine.Des, 8)
        : throw Unsupported();

    private static NotSupportedException Unsupported() => new("Its encryption is not supported.");

    /// <summary>Turns what BouncyCastle throws for damaged or unknown data into one exception.</summary>
    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e)
            when (e
                    is not (
                        NotSupportedException
                        or InvalidDataException
                        or OperationCanceledException
                    )
            )
        {
            throw new InvalidDataException("Its data is damaged or not supported.");
        }
    }
}
