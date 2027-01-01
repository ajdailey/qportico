using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Digests;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>Hashes the first bytes into the second, which can be a part of the first.</summary>
internal delegate void HashInto(ReadOnlySpan<byte> data, Span<byte> hash);

/// <summary>
/// PBKDF2 (RFC 8018 Sec 5.2) with HMAC (RFC 2104). BouncyCastle's leaves the passphrase in memory and nothing
/// stops .NET's, so only the hash is theirs.
/// </summary>
/// <remarks>
/// Each hash is one call without a state between the calls: the garbage collector can move the state of
/// BouncyCastle's digests while the derivation runs, and leaves the old bytes. .NET has no SHA-224: that is a
/// digest of BouncyCastle for each hash.
/// </remarks>
/// <param name="block">The bytes of a block of the hash.</param>
/// <param name="size">The bytes of the hash.</param>
/// <param name="hash">Hashes.</param>
internal sealed class Pbkdf2(int block, int size, HashInto hash)
{
#pragma warning disable CA5350 // The file names it; an HMAC with SHA-1 is not broken.
    internal static readonly Pbkdf2 Sha1 = new(64, 20, (data, hash) => SHA1.HashData(data, hash));
#pragma warning restore CA5350

    internal static readonly Pbkdf2 Sha224 = new(64, 28, HashSha224);

    internal static readonly Pbkdf2 Sha256 = new(64, 32, (data, hash) =>
        SHA256.HashData(data, hash)
    );

    internal static readonly Pbkdf2 Sha384 = new(128, 48, (data, hash) =>
        SHA384.HashData(data, hash)
    );

    internal static readonly Pbkdf2 Sha512 = new(128, 64, (data, hash) =>
        SHA512.HashData(data, hash)
    );

    /// <summary>Derives a key.</summary>
    /// <param name="passphrase">The passphrase.</param>
    /// <param name="salt">The salt.</param>
    /// <param name="iterations">At least 1.</param>
    /// <param name="length">The bytes of the key.</param>
    /// <param name="cancel">Looked at in each iteration.</param>
    /// <returns>The key; the caller disposes it.</returns>
    internal Secret Derive(
        Secret passphrase,
        ReadOnlySpan<byte> salt,
        int iterations,
        int length,
        CancellationToken cancel
    )
    {
        // Each has its pad in front, and behind it what is hashed.
        using var first = new Secret(block + salt.Length + sizeof(int));
        using var inner = new Secret(block + size);
        using var outer = new Secret(block + size);
        using var sum = new Secret(size);
        var key = new Secret(length);
        try
        {
            FillPads(passphrase, inner.Span[..block], outer.Span[..block]);
            inner.Span[..block].CopyTo(first.Span);
            salt.CopyTo(first.Span[block..]);
            for (var at = 0; at < length; at += size)
            {
                BinaryPrimitives.WriteInt32BigEndian(first.Span[^sizeof(int)..], (at / size) + 1);
                hash(first.Span, outer.Span[block..]);
                hash(outer.Span, inner.Span[block..]);
                inner.Span[block..].CopyTo(sum.Span);
                for (var i = 1; i < iterations; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    hash(inner.Span, outer.Span[block..]);
                    hash(outer.Span, inner.Span[block..]);
                    Mix(inner.Span[block..], sum.Span);
                }
                var part = key.Span[at..];
                sum.Span[..Math.Min(part.Length, size)].CopyTo(part);
            }
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private void FillPads(Secret passphrase, Span<byte> inner, Span<byte> outer)
    {
        Secret.Clear(inner);
        if (passphrase.Length > block)
        {
            hash(passphrase.Span, inner[..size]);
        }
        else
        {
            passphrase.Span.CopyTo(inner);
        }
        for (var i = 0; i < block; i++)
        {
            outer[i] = (byte)(inner[i] ^ 0x5C);
            inner[i] ^= 0x36;
        }
    }

    private static void Mix(ReadOnlySpan<byte> value, Span<byte> sum)
    {
        for (var i = 0; i < sum.Length; i++)
        {
            sum[i] ^= value[i];
        }
    }

    private static void HashSha224(ReadOnlySpan<byte> data, Span<byte> hash)
    {
        var digest = new Sha224Digest();
        digest.BlockUpdate(data);
        // Clears what the digest holds as well.
        digest.DoFinal(hash);
    }
}
