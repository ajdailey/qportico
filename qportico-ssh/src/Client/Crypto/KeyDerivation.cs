using System.Buffers.Binary;
using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>What a derived key is for; the letter is that of the direction to the host.</summary>
internal enum KeyUse
{
    InitialVector = 'A',
    Encryption = 'C',
    Integrity = 'E',
}

/// <summary>Everything both sides hash and the host signs (RFC 4253 Sec 8).</summary>
internal readonly ref struct ExchangeRecord
{
    /// <summary>Our version line without its end.</summary>
    internal required ReadOnlySpan<byte> ClientVersion { get; init; }

    internal required ReadOnlySpan<byte> HostVersion { get; init; }

    /// <summary>The payload of our <c>KEXINIT</c>, its type included.</summary>
    internal required ReadOnlySpan<byte> ClientInit { get; init; }

    internal required ReadOnlySpan<byte> HostInit { get; init; }

    internal required ReadOnlySpan<byte> HostKey { get; init; }

    internal required ReadOnlySpan<byte> ClientValue { get; init; }

    internal required ReadOnlySpan<byte> HostValue { get; init; }
}

/// <summary>Derives the keys of one key exchange (RFC 4253 Sec 7.2).</summary>
/// <param name="hash">The hash of the key exchange.</param>
/// <param name="shared">K, encoded with its length. The caller keeps it and disposes it.</param>
/// <param name="exchangeHash">H of this key exchange.</param>
/// <param name="sessionId">H of the connection's first key exchange.</param>
internal sealed class KeyDerivation(
    HashAlgorithmName hash,
    Secret shared,
    ReadOnlyMemory<byte> exchangeHash,
    ReadOnlyMemory<byte> sessionId
)
{
    /// <summary>Computes H.</summary>
    internal static byte[] ExchangeHash(
        HashAlgorithmName hash,
        in ExchangeRecord record,
        Secret shared
    )
    {
        using var hasher = IncrementalHash.CreateHash(hash);
        AppendString(hasher, record.ClientVersion);
        AppendString(hasher, record.HostVersion);
        AppendString(hasher, record.ClientInit);
        AppendString(hasher, record.HostInit);
        AppendString(hasher, record.HostKey);
        AppendString(hasher, record.ClientValue);
        AppendString(hasher, record.HostValue);
        hasher.AppendData(shared.Span);
        return hasher.GetHashAndReset();
    }

    /// <summary>Derives one key; the caller disposes it.</summary>
    /// <param name="use">What it is for.</param>
    /// <param name="toHost">True for the direction to the host.</param>
    /// <param name="length">Its bytes.</param>
    internal Secret Derive(KeyUse use, bool toHost, int length)
    {
        using var hasher = IncrementalHash.CreateHash(hash);
        var step = hasher.HashLengthInBytes;
        using var blocks = new Secret((length + step - 1) / step * step);
        for (var done = 0; done < blocks.Length; done += step)
        {
            hasher.AppendData(shared.Span);
            hasher.AppendData(exchangeHash.Span);
            if (done == 0)
            {
                hasher.AppendData([(byte)((int)use + (toHost ? 0 : 1))]);
                hasher.AppendData(sessionId.Span);
            }
            else
            {
                hasher.AppendData(blocks.Span[..done]);
            }
            hasher.GetHashAndReset(blocks.Span[done..]);
        }
        return new Secret(blocks.Span[..length]);
    }

    private static void AppendString(IncrementalHash hasher, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        hasher.AppendData(length);
        hasher.AppendData(value);
    }
}
