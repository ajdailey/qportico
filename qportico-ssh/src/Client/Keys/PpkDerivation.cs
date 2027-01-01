using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The key and the MAC of a <c>.ppk</c> file. Version 3 uses Argon2 and SHA-256, version 2 SHA-1 without
/// a salt.
/// </summary>
/// <param name="version">2 or 3.</param>
internal sealed class PpkDerivation(int version)
{
    private const int _sha1Size = 20;

    /// <summary>A key and a vector of AES-256, then a key of the MAC.</summary>
    private const int _cipherSize = 32 + 16;

    /// <summary>Null for version 2 and for a file without encryption.</summary>
    private (Argon2Cost Cost, byte[] Salt)? Argon { get; init; }

    internal int MacSize => version == 3 ? SHA256.HashSizeInBytes : _sha1Size;

    /// <summary>Takes the lines about Argon2, and checks them before any memory is taken.</summary>
    internal static PpkDerivation Read(ref PpkLines lines)
    {
        var variant = lines.Take("Key-Derivation") switch
        {
            "Argon2d" => Argon2Variant.D,
            "Argon2i" => Argon2Variant.I,
            "Argon2id" => Argon2Variant.Id,
            _ => throw new NotSupportedException("Its key derivation is not supported."),
        };
        var memory = lines.TakeNumber("Argon2-Memory");
        var passes = lines.TakeNumber("Argon2-Passes");
        var threads = lines.TakeNumber("Argon2-Parallelism");
        var salt = lines.TakeSalt("Argon2-Salt");
        DerivationLimits.Check("KB of memory for Argon2", memory, DerivationLimits.ArgonKilobytes);
        DerivationLimits.Check("threads for Argon2", threads, DerivationLimits.ArgonThreads);
        DerivationLimits.Check(
            "KB of work for Argon2",
            // Each factor has at most ten digits, so this cannot overflow.
            memory * Math.Min(passes, DerivationLimits.ArgonWork + 1),
            DerivationLimits.ArgonWork
        );
        // RFC 9106 Sec 3.1.
        if (memory < 8 * threads)
        {
            throw new InvalidDataException("Its key derivation is damaged.");
        }
        return new PpkDerivation(version: 3)
        {
            // Within the limits, so each fits.
            Argon = (new Argon2Cost(variant, (uint)passes, (uint)memory, (uint)threads), salt),
        };
    }

    /// <summary>Returns the key and the vector of the cipher, then the key of the MAC.</summary>
    /// <param name="passphrase">Nobody may clear it before the call has ended.</param>
    /// <param name="workers">Help with a file that has more than one lane; null for no help.</param>
    /// <param name="cancel">Ends Argon2. The older way takes no time.</param>
    internal Secret Derive(Secret passphrase, Workers? workers, CancellationToken cancel)
    {
        if (Argon is (var cost, var salt))
        {
            var argon2 = new Argon2 { Start = workers is null ? null : Help };
            return argon2.Derive(
                passphrase.Span,
                salt,
                cost,
                _cipherSize + SHA256.HashSizeInBytes,
                cancel
            );
        }
        return Fill(_cipherSize + _sha1Size, material =>
        {
            using var hashes = new Secret(2 * _sha1Size);
            Span<byte> number = stackalloc byte[sizeof(uint)];
            for (var i = 0; i < 2; i++)
            {
                BinaryPrimitives.WriteInt32BigEndian(number, i);
                Sha1(number, passphrase.Span, hashes.Span.Slice(i * _sha1Size, _sha1Size));
            }
            hashes.Span[..32].CopyTo(material.Span);
            // The vector stays zero.
            MacKey(passphrase.Span, material.Span[_cipherSize..]);
        });

        void Help(IThreadPoolWorkItem helper) =>
            // Closed workers start nothing, and cancel the derivation.
            workers.TryStart("argon2-lanes", _ =>
            {
                helper.Execute();
                return Task.CompletedTask;
            });
    }

    /// <summary>The key of the MAC in a file without encryption, which protects nothing.</summary>
    internal Secret PlainMacKey()
    {
        return version == 3 ? new Secret(0) : Fill(_sha1Size, key => MacKey([], key.Span));
    }

    /// <summary>Makes a secret, which is cleared when filling it fails.</summary>
    private static Secret Fill(int length, Action<Secret> fill)
    {
        var secret = new Secret(length);
        try
        {
            fill(secret);
            return secret;
        }
        catch
        {
            secret.Dispose();
            throw;
        }
    }

    /// <summary>Compares the MAC over the whole content in constant time.</summary>
    internal bool IsMac(
        ReadOnlySpan<byte> mac,
        ReadOnlySpan<byte> key,
        PublicKey publicKey,
        string encryption,
        ReadOnlySpan<byte> comment,
        ReadOnlySpan<byte> data
    )
    {
        using var hash = IncrementalHash.CreateHMAC(
            version == 3 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1,
            key
        );
        Append(hash, Encoding.ASCII.GetBytes(publicKey.Type));
        Append(hash, Encoding.ASCII.GetBytes(encryption));
        Append(hash, comment);
        Append(hash, publicKey.Blob.Span);
        Append(hash, data);
        return CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), mac);
    }

    /// <summary>Adds an SSH string.</summary>
    private static void Append(IncrementalHash hash, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        hash.AppendData(length);
        hash.AppendData(value);
    }

    private static void MacKey(ReadOnlySpan<byte> passphrase, Span<byte> key) =>
        Sha1("putty-private-key-file-mac-key"u8, passphrase, key);

    private static void Sha1(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Span<byte> result)
    {
        using var both = new Secret(first.Length + second.Length);
        first.CopyTo(both.Span);
        second.CopyTo(both.Span[first.Length..]);
#pragma warning disable CA5350 // Version 2 of the format prescribes it.
        SHA1.HashData(both.Span, result);
#pragma warning restore CA5350
    }
}
