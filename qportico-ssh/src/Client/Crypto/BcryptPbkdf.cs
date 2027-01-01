using System.Buffers.Binary;
using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// bcrypt-pbkdf, which encrypts OpenSSH's key files. Neither .NET nor BouncyCastle has it. The steps are
/// PBKDF2's (RFC 2898) with <see cref="EksBlowfish"/> as the function, and the bytes of all blocks mixed.
/// </summary>
internal static class BcryptPbkdf
{
    private const int _hashSize = EksBlowfish.InputSize;
    private const int _blockSize = EksBlowfish.OutputSize;

    /// <summary>Derives a key. Its time grows with the rounds and with each 32 bytes of the result.</summary>
    /// <param name="passphrase">Not empty.</param>
    /// <param name="salt">8 to 64 bytes.</param>
    /// <param name="rounds">1 to <see cref="DerivationLimits.BcryptRounds"/>.</param>
    /// <param name="length">4 to 64 bytes, in steps of 4.</param>
    /// <param name="cancel">Seen before each run of the hash, which takes some milliseconds.</param>
    /// <param name="beforeHash">Called before each run of the hash, and before the cancel is looked at.</param>
    /// <returns>The key; the caller disposes it.</returns>
    /// <exception cref="ArgumentException">A value is out of its range. Nothing was computed.</exception>
    internal static Secret Derive(
        ReadOnlySpan<byte> passphrase,
        ReadOnlySpan<byte> salt,
        int rounds,
        int length,
        CancellationToken cancel,
        Action? beforeHash = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(passphrase.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(salt.Length, DerivationLimits.LeastSalt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(salt.Length, DerivationLimits.MostSalt);
        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rounds, DerivationLimits.BcryptRounds);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, sizeof(uint));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, DerivationLimits.MostOutput);
        ArgumentOutOfRangeException.ThrowIfNotEqual(length % sizeof(uint), 0);

        var key = new Secret(length);
        try
        {
            Fill(key.Span, passphrase, salt, rounds, beforeHash, cancel);
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static void Fill(
        Span<byte> key,
        ReadOnlySpan<byte> passphrase,
        ReadOnlySpan<byte> salt,
        int rounds,
        Action? beforeHash,
        CancellationToken cancel
    )
    {
        using var blowfish = new EksBlowfish();
        using var hashedPassphrase = new Secret(_hashSize);
        using var hashedSalt = new Secret(_hashSize);
        using var last = new Secret(_blockSize);
        using var sum = new Secret(_blockSize);
        SHA512.HashData(passphrase, hashedPassphrase.Span);
        Span<byte> counted = stackalloc byte[salt.Length + sizeof(uint)];
        salt.CopyTo(counted);

        var blocks = (key.Length + _blockSize - 1) / _blockSize;
        for (var block = 0; block < blocks; block++)
        {
            BinaryPrimitives.WriteInt32BigEndian(counted[salt.Length..], block + 1);
            SHA512.HashData(counted, hashedSalt.Span);
            Secret.Clear(sum.Span);
            for (var round = 0; round < rounds; round++)
            {
                if (round > 0)
                {
                    SHA512.HashData(last.Span, hashedSalt.Span);
                }
                beforeHash?.Invoke();
                cancel.ThrowIfCancellationRequested();
                blowfish.Hash(hashedPassphrase.Span, hashedSalt.Span, last.Span);
                for (var i = 0; i < _blockSize; i++)
                {
                    sum.Span[i] ^= last.Span[i];
                }
            }
            for (var i = 0; (i * blocks) + block < key.Length; i++)
            {
                key[(i * blocks) + block] = sum.Span[i];
            }
        }
    }
}
