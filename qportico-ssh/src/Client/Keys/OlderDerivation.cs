using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Crypto.Digests;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The derivations before PBES2: PBKDF1 (RFC 8018 Sec 5.1) and that of PKCS #12 (RFC 7292 Appendix B).
/// BouncyCastle's leave the passphrase in memory.
/// </summary>
/// <param name="Algorithm">Its number in the file.</param>
/// <param name="Cipher">What the key is for.</param>
/// <param name="Hash">The hash. All of them have blocks of <see cref="BlockSize"/> bytes, except MD2.</param>
/// <param name="HashSize">The bytes of the hash.</param>
internal sealed record OlderDerivation(
    DerObjectIdentifier Algorithm,
    PemCipher Cipher,
    HashInto Hash,
    int HashSize
)
{
    /// <summary>Which of its two results PKCS #12 derives.</summary>
    internal const byte Key = 1;

    internal const byte Vector = 2;

    /// <summary>The block of SHA-1, the only hash of PKCS #12 here.</summary>
    internal const int BlockSize = 64;

    private static readonly OlderDerivation[] _all =
    [
        Md2(PkcsObjectIdentifiers.PbeWithMD2AndDesCbc, PemEngine.Des, 8),
        Md2(PkcsObjectIdentifiers.PbeWithMD2AndRC2Cbc, PemEngine.Rc2, 8),
        Md5(PkcsObjectIdentifiers.PbeWithMD5AndDesCbc, PemEngine.Des, 8),
        Md5(PkcsObjectIdentifiers.PbeWithMD5AndRC2Cbc, PemEngine.Rc2, 8),
        Sha1(PkcsObjectIdentifiers.PbeWithSha1AndDesCbc, PemEngine.Des, 8),
        Sha1(PkcsObjectIdentifiers.PbeWithSha1AndRC2Cbc, PemEngine.Rc2, 8),
        Sha1(PkcsObjectIdentifiers.PbeWithShaAnd128BitRC4, PemEngine.Rc4, 16),
        Sha1(PkcsObjectIdentifiers.PbeWithShaAnd40BitRC4, PemEngine.Rc4, 5),
        Sha1(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc, PemEngine.TripleDes, 24),
        Sha1(PkcsObjectIdentifiers.PbeWithShaAnd2KeyTripleDesCbc, PemEngine.TripleDes, 16),
        Sha1(PkcsObjectIdentifiers.PbeWithShaAnd128BitRC2Cbc, PemEngine.Rc2, 16),
        Sha1(PkcsObjectIdentifiers.PbewithShaAnd40BitRC2Cbc, PemEngine.Rc2, 5),
    ];

    /// <summary>Whether it is one of PKCS #12, which takes the passphrase in UTF-16.</summary>
    internal bool IsPkcs12 { get; } =
        Algorithm.Id.StartsWith(PkcsObjectIdentifiers.Pkcs12PbeIds, StringComparison.Ordinal);

#pragma warning disable CA5350, CA5351 // The files prescribe them; nothing is protected with them here.
    private static OlderDerivation Sha1(DerObjectIdentifier algorithm, PemEngine engine, int key) =>
        new(algorithm, new(engine, key), (data, hash) => SHA1.HashData(data, hash), 20);

    private static OlderDerivation Md5(DerObjectIdentifier algorithm, PemEngine engine, int key) =>
        new(algorithm, new(engine, key), (data, hash) => MD5.HashData(data, hash), 16);
#pragma warning restore CA5350, CA5351

    /// <summary>.NET has no MD2. The digest is a new one for each hash, and clears what it holds.</summary>
    private static OlderDerivation Md2(DerObjectIdentifier algorithm, PemEngine engine, int key) =>
        new(
            algorithm,
            new(engine, key),
            (data, hash) =>
            {
                var digest = new MD2Digest();
                digest.BlockUpdate(data);
                digest.DoFinal(hash);
            },
            16
        );

    /// <returns>Null for an algorithm we do not know.</returns>
    internal static OlderDerivation? Find(DerObjectIdentifier algorithm) =>
        Array.Find(_all, each => each.Algorithm.Equals(algorithm));

    /// <summary>Derives the key, followed by the vector.</summary>
    /// <param name="passphrase">The passphrase in UTF-8.</param>
    /// <param name="salt">The salt.</param>
    /// <param name="iterations">At least 1.</param>
    /// <param name="hasEnd">Whether PKCS #12 gets the two zero bytes behind the passphrase.</param>
    /// <param name="cancel">Looked at in each iteration.</param>
    /// <returns>Both; the caller disposes it.</returns>
    internal Secret Derive(
        Secret passphrase,
        ReadOnlySpan<byte> salt,
        int iterations,
        bool hasEnd,
        CancellationToken cancel
    )
    {
        var result = new Secret(Cipher.KeySize + Cipher.BlockSize);
        try
        {
            if (IsPkcs12)
            {
                using var text = hasEnd ? Encode(passphrase) : new Secret(0);
                var key = result.Span[..Cipher.KeySize];
                FillPkcs12(Key, text, salt, iterations, key, cancel);
                FillPkcs12(Vector, text, salt, iterations, result.Span[Cipher.KeySize..], cancel);
            }
            else
            {
                FillPbkdf1(passphrase, salt, iterations, result.Span, cancel);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>PBKDF1: the hash of the hash, and so on.</summary>
    private void FillPbkdf1(
        Secret passphrase,
        ReadOnlySpan<byte> salt,
        int iterations,
        Span<byte> result,
        CancellationToken cancel
    )
    {
        using var first = new Secret(passphrase.Length + salt.Length);
        passphrase.Span.CopyTo(first.Span);
        salt.CopyTo(first.Span[passphrase.Length..]);
        using var hash = new Secret(HashSize);
        Hash(first.Span, hash.Span);
        Repeat(hash, iterations, cancel);
        hash.Span[..result.Length].CopyTo(result);
    }

    /// <summary>The derivation of PKCS #12; the names are those of the RFC.</summary>
    /// <param name="id">What the result is for.</param>
    /// <param name="text">The passphrase as <see cref="Encode"/> writes it.</param>
    /// <param name="salt">The salt.</param>
    /// <param name="iterations">At least 1.</param>
    /// <param name="result">Filled.</param>
    /// <param name="cancel">Looked at in each iteration.</param>
    internal void FillPkcs12(
        byte id,
        Secret text,
        ReadOnlySpan<byte> salt,
        int iterations,
        Span<byte> result,
        CancellationToken cancel
    )
    {
        const int v = BlockSize;
        var saltSize = RoundUp(salt.Length, v);
        // D, and I behind it: the salt and the passphrase.
        using var both = new Secret(v + saltSize + RoundUp(text.Length, v));
        both.Span[..v].Fill(id);
        FillRepeated(salt, both.Span.Slice(v, saltSize));
        FillRepeated(text.Span, both.Span[(v + saltSize)..]);
        using var a = new Secret(HashSize);
        using var b = new Secret(v);
        while (!result.IsEmpty)
        {
            Hash(both.Span, a.Span);
            Repeat(a, iterations, cancel);
            var count = Math.Min(result.Length, a.Length);
            a.Span[..count].CopyTo(result);
            result = result[count..];
            FillRepeated(a.Span, b.Span);
            for (var at = v; at < both.Length; at += v)
            {
                AddAndOne(both.Span.Slice(at, v), b.Span);
            }
        }
    }

    /// <summary>
    /// UTF-16 with the high byte first and two zero bytes at the end, also of an empty passphrase.
    /// </summary>
    internal static Secret Encode(Secret passphrase)
    {
        var text = new Secret(sizeof(char) * (Encoding.UTF8.GetCharCount(passphrase.Span) + 1));
        try
        {
            var units = MemoryMarshal.Cast<byte, ushort>(text.Span);
            Encoding.UTF8.GetChars(passphrase.Span, MemoryMarshal.Cast<ushort, char>(units));
            if (BitConverter.IsLittleEndian)
            {
                BinaryPrimitives.ReverseEndianness(units, units);
            }
            return text;
        }
        catch
        {
            text.Dispose();
            throw;
        }
    }

    private void Repeat(Secret hash, int iterations, CancellationToken cancel)
    {
        for (var i = 1; i < iterations; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Hash(hash.Span, hash.Span);
        }
    }

    private static int RoundUp(int length, int block) => (length + block - 1) / block * block;

    private static void FillRepeated(ReadOnlySpan<byte> value, Span<byte> target)
    {
        for (; !target.IsEmpty; target = target[Math.Min(value.Length, target.Length)..])
        {
            value[..Math.Min(value.Length, target.Length)].CopyTo(target);
        }
    }

    /// <summary>Adds a number of the same length and 1, without what does not fit.</summary>
    private static void AddAndOne(Span<byte> sum, ReadOnlySpan<byte> value)
    {
        var carry = 1;
        for (var i = sum.Length - 1; i >= 0; i--)
        {
            carry += sum[i] + value[i];
            sum[i] = (byte)carry;
            carry >>= 8;
        }
    }
}
