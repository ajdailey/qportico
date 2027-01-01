using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>Makes the cipher of one direction from its negotiated names and the derived keys.</summary>
internal static class PacketCiphers
{
    /// <summary>Whether the cipher authenticates by itself, so that no MAC is negotiated.</summary>
    internal static bool HasOwnTag(string cipher) =>
        cipher is "aes256-gcm@openssh.com" or "aes128-gcm@openssh.com" or _chaCha;

    /// <summary>
    /// Whether someone in the middle can remove packets unseen when the key exchange is not strict
    /// (CVE-2023-48795).
    /// </summary>
    internal static bool NeedsStrict(string cipher, string? mac) =>
        cipher == _chaCha
        || (
            cipher.EndsWith("-cbc", StringComparison.Ordinal)
            && mac?.EndsWith(_encryptThenMac, StringComparison.Ordinal) == true
        );

    /// <summary>
    /// The bytes one key may protect: 1 GiB (RFC 4253 Sec 9), and 64 MiB with 3DES, whose blocks of 64
    /// bits repeat early (RFC 4344 Sec 3.2).
    /// </summary>
    internal static long MostBytes(string cipher) => cipher == _tripleDes ? 1L << 26 : 1L << 30;

    /// <summary>Derives the keys and makes the cipher.</summary>
    /// <param name="cipher">The cipher's SSH name.</param>
    /// <param name="mac">The MAC's SSH name; not used when the cipher has its own tag.</param>
    /// <param name="keys">The keys of this key exchange.</param>
    /// <param name="toHost">True for the direction to the host.</param>
    internal static PacketCipher Create(
        string cipher,
        string? mac,
        KeyDerivation keys,
        bool toHost
    ) =>
        cipher switch
        {
            "aes256-gcm@openssh.com" => CreateGcm(32, keys, toHost),
            "aes128-gcm@openssh.com" => CreateGcm(16, keys, toHost),
            "aes256-ctr" => CreateCounter(32, mac, keys, toHost),
            "aes128-ctr" => CreateCounter(16, mac, keys, toHost),
            _chaCha => CreateChaCha(keys, toHost),
            "aes256-cbc" => CreateChained(Aes.Create, 32, mac, keys, toHost),
            "aes128-cbc" => CreateChained(Aes.Create, 16, mac, keys, toHost),
#pragma warning disable CA5350 // Reached only for a host for which the user allows weak algorithms.
            _tripleDes => CreateChained(TripleDES.Create, 24, mac, keys, toHost),
#pragma warning restore CA5350
            _ => throw new ArgumentException($"No cipher is named {cipher}.", nameof(cipher)),
        };

    private const string _chaCha = "chacha20-poly1305@openssh.com";
    private const string _tripleDes = "3des-cbc";
    private const string _encryptThenMac = "-etm@openssh.com";

    private static GcmCipher CreateGcm(int keySize, KeyDerivation keys, bool toHost)
    {
        using var key = keys.Derive(KeyUse.Encryption, toHost, keySize);
        using var nonce = keys.Derive(KeyUse.InitialVector, toHost, GcmCipher.NonceSize);
        return new GcmCipher(key.Span, nonce.Span);
    }

    private static ChaChaCipher CreateChaCha(KeyDerivation keys, bool toHost)
    {
        using var key = keys.Derive(KeyUse.Encryption, toHost, ChaChaCipher.KeySize);
        return new ChaChaCipher(key.Span);
    }

    private static CtrHmacCipher CreateCounter(
        int keySize,
        string? mac,
        KeyDerivation keys,
        bool toHost
    )
    {
        var (hash, macSize, encryptThenMac) = FindMac(mac);
        using var key = keys.Derive(KeyUse.Encryption, toHost, keySize);
        using var counter = keys.Derive(KeyUse.InitialVector, toHost, AesCounter.BlockSize);
        using var macKey = keys.Derive(KeyUse.Integrity, toHost, macSize);
        return new CtrHmacCipher(key.Span, counter.Span, hash, macKey.Span, encryptThenMac);
    }

    private static CbcHmacCipher CreateChained(
        Func<SymmetricAlgorithm> create,
        int keySize,
        string? mac,
        KeyDerivation keys,
        bool toHost
    )
    {
        var cipher = create();
        try
        {
            var (hash, macSize, encryptThenMac) = FindMac(mac);
            using var key = keys.Derive(KeyUse.Encryption, toHost, keySize);
            using var vector = keys.Derive(KeyUse.InitialVector, toHost, cipher.BlockSize / 8);
            using var macKey = keys.Derive(KeyUse.Integrity, toHost, macSize);
            cipher.SetKey(key.Span);
            return new CbcHmacCipher(cipher, vector.Span, hash, macKey.Span, encryptThenMac);
        }
        catch
        {
            cipher.Dispose();
            throw;
        }
    }

    private static (HashAlgorithmName Hash, int Size, bool EncryptThenMac) FindMac(string? name) =>
        name switch
        {
            "hmac-sha2-256" + _encryptThenMac => (HashAlgorithmName.SHA256, 32, true),
            "hmac-sha2-512" + _encryptThenMac => (HashAlgorithmName.SHA512, 64, true),
            "hmac-sha2-256" => (HashAlgorithmName.SHA256, 32, false),
            "hmac-sha2-512" => (HashAlgorithmName.SHA512, 64, false),
            "hmac-sha1" => (HashAlgorithmName.SHA1, 20, false),
            _ => throw new ArgumentException($"No MAC is named {name}.", nameof(name)),
        };
}
