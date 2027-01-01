using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Every cipher with every MAC, and a reader that opens packets the way a socket does.</summary>
internal static class CipherCases
{
    /// <summary>With a plain MAC, over the plain text.</summary>
    internal static readonly string[] Older =
    [
        "aes128-ctr hmac-sha2-256",
        "aes256-ctr hmac-sha2-512",
        "aes256-ctr hmac-sha1",
        "aes256-cbc hmac-sha1",
        "aes128-cbc hmac-sha2-256",
        "3des-cbc hmac-sha1",
    ];

    internal static readonly string[] All =
    [
        "aes256-gcm@openssh.com",
        "aes128-gcm@openssh.com",
        "chacha20-poly1305@openssh.com",
        "aes256-ctr hmac-sha2-256-etm@openssh.com",
        "aes128-ctr hmac-sha2-512-etm@openssh.com",
        "aes256-cbc hmac-sha2-256-etm@openssh.com",
        "3des-cbc hmac-sha2-512-etm@openssh.com",
        .. Older,
    ];

    internal static TheoryData<string> Data => new(All);

    /// <summary>Makes the cipher of one direction; the same arguments give the same keys.</summary>
    internal static PacketCipher Create(string names, bool toHost = true)
    {
        using var shared = new Secret([0, 0, 0, 1, 7]);
        var keys = new KeyDerivation(HashAlgorithmName.SHA256, shared, new byte[32], new byte[32]);
        var parts = names.Split(' ');
        return PacketCiphers.Create(parts[0], parts.ElementAtOrDefault(1), keys, toHost);
    }

    /// <summary>
    /// Makes a cipher from fixed keys, without deriving them, and with a small largest packet for
    /// the MACs: a damaged packet costs a whole largest one, and the fuzzing makes many.
    /// </summary>
    internal static PacketCipher CreateSmall(string names)
    {
        // 3DES refuses a key whose parts are equal.
        ReadOnlySpan<byte> key = [.. Enumerable.Range(0, 64).Select(at => (byte)at)];
        if (!names.Contains(' '))
        {
            return names.StartsWith("chacha", StringComparison.Ordinal)
                ? new ChaChaCipher(key)
                : new GcmCipher(
                    key[..(names.StartsWith("aes256", StringComparison.Ordinal) ? 32 : 16)],
                    key[..12]
                );
        }
        var hash = TagSize(names) switch
        {
            64 => HashAlgorithmName.SHA512,
            32 => HashAlgorithmName.SHA256,
            _ => HashAlgorithmName.SHA1,
        };
        var encryptThenMac = !Older.Contains(names);
        return names.Contains("cbc", StringComparison.Ordinal)
            ? CreateChained(names, key, key[..BlockSize(names)], hash, key, encryptThenMac, 512)
            : new CtrHmacCipher(key[..32], key[..16], hash, key, encryptThenMac, largest: 512);
    }

    /// <summary>Makes a CBC cipher from given values.</summary>
    /// <param name="names">Its name first.</param>
    /// <param name="key">Has at least the bytes it needs.</param>
    /// <param name="vector">The initial vector.</param>
    /// <param name="hash">The hash of the MAC.</param>
    /// <param name="macKey">The key of the MAC.</param>
    /// <param name="encryptThenMac">The form of the MAC.</param>
    /// <param name="largest">The most <c>packet_length</c> can be.</param>
    internal static CbcHmacCipher CreateChained(
        string names,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> vector,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> macKey,
        bool encryptThenMac,
        int largest = WireLimits.Packet
    )
    {
        var type = names.Split('-')[0];
        var size =
            type == "aes256" ? 32
            : type == "aes128" ? 16
            : 24;
#pragma warning disable CA5350, CA2000 // The cipher under test, which the result owns.
        SymmetricAlgorithm cipher = size == 24 ? TripleDES.Create() : Aes.Create();
#pragma warning restore CA5350, CA2000
        cipher.SetKey(key[..size]);
        return new CbcHmacCipher(cipher, vector, hash, macKey, encryptThenMac, largest);
    }

    /// <summary>Protects a payload and returns the bytes to send.</summary>
    internal static byte[] Send(
        this PacketCipher cipher,
        uint sequence,
        ReadOnlySpan<byte> payload,
        int multiple = 0
    )
    {
        var buffer = new byte[PacketCipher.BufferSize];
        payload.CopyTo(buffer.AsSpan(PacketCipher.PayloadStart));
        return buffer[..cipher.Seal(sequence, buffer, payload.Length, multiple)];
    }

    /// <summary>
    /// Protects a packet whose lengths the test chose; <paramref name="packet"/> has no tag.
    /// </summary>
    internal static byte[] Protect(PacketCipher cipher, uint sequence, byte[] packet, int tagSize)
    {
        byte[] buffer = [.. packet, .. new byte[tagSize]];
        cipher.Protect(sequence, buffer);
        return buffer;
    }

    internal static int TagSize(string names) =>
        names.Contains("sha2-512", StringComparison.Ordinal) ? 64
        : names.Contains("sha2-256", StringComparison.Ordinal) ? 32
        : names.Contains("sha1", StringComparison.Ordinal) ? 20
        : 16;

    /// <summary>What the encrypted part of a packet is a multiple of.</summary>
    internal static int BlockSize(string names) =>
        names.StartsWith("3des", StringComparison.Ordinal) ? 8 : 16;

    /// <summary>Reads what the cipher asks for, one stage after another.</summary>
    /// <param name="cipher">The cipher that opens the packet.</param>
    /// <param name="sequence">The packet's number.</param>
    /// <param name="stream">What arrives; zeros follow its end.</param>
    /// <param name="read">The bytes asked for, also when the packet is refused.</param>
    /// <returns>The payload.</returns>
    internal static byte[] Receive(
        this PacketCipher cipher,
        uint sequence,
        ReadOnlySpan<byte> stream,
        out int read
    )
    {
        var buffer = new byte[cipher.Needed];
        read = 0;
        while (true)
        {
            var needed = cipher.Needed;
            Array.Resize(ref buffer, needed);
            var end = Math.Min(needed, stream.Length);
            if (end > read)
            {
                stream[read..end].CopyTo(buffer.AsSpan(read));
            }
            read = needed;
            if (cipher.Open(sequence, buffer.AsSpan(0, needed), out var payload))
            {
                return buffer[payload];
            }
        }
    }
}
