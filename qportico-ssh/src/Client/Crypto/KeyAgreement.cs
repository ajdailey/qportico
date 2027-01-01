using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Prng;
using Org.BouncyCastle.Security;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Our half of one key exchange: a new key pair, used for one <see cref="Agree"/> and cleared on
/// dispose. The numbers of a finite-field exchange stay in BouncyCastle's objects until collected.
/// </summary>
internal abstract class KeyAgreement(HashAlgorithmName hash) : IDisposable
{
    /// <summary>BouncyCastle's source of random numbers: the system's own.</summary>
    internal static SecureRandom Random { get; } = new(new CryptoApiRandomGenerator());

    /// <summary>The hash of this key exchange, also for deriving keys.</summary>
    internal HashAlgorithmName Hash { get; } = hash;

    /// <summary>Our public value: the contents of the string or number that message 30 holds.</summary>
    internal abstract ReadOnlyMemory<byte> PublicValue { get; }

    /// <summary>Computes the shared secret K from the host's public value.</summary>
    /// <param name="hostValue">The contents of the string or number in message 31.</param>
    /// <returns>K as it enters the hashes, with its length in front; the caller disposes it.</returns>
    /// <exception cref="ProtocolException">The value is not one a host may send.</exception>
    internal abstract Secret Agree(ReadOnlySpan<byte> hostValue);

    /// <summary>Computes H, which the host signs.</summary>
    internal byte[] ExchangeHash(in ExchangeRecord record, Secret shared) =>
        KeyDerivation.ExchangeHash(Hash, record, shared);

    /// <summary>Prepares the keys of this exchange; the caller keeps K until they are derived.</summary>
    internal KeyDerivation DeriveKeys(
        Secret shared,
        ReadOnlyMemory<byte> exchangeHash,
        ReadOnlyMemory<byte> sessionId
    ) => new(Hash, shared, exchangeHash, sessionId);

    /// <summary>Makes a key pair for a key exchange we offer.</summary>
    /// <param name="name">Its SSH name.</param>
    internal static KeyAgreement Create(string name) =>
        name switch
        {
            "mlkem768x25519-sha256" => new HybridKem(new MlKem768(), HashAlgorithmName.SHA256),
            "sntrup761x25519-sha512" or "sntrup761x25519-sha512@openssh.com" => new HybridKem(
                new Sntrup761(),
                HashAlgorithmName.SHA512
            ),
            "curve25519-sha256" or "curve25519-sha256@libssh.org" => new Curve25519(),
            "ecdh-sha2-nistp256" => new NistEcdh(NistCurve.P256),
            "ecdh-sha2-nistp384" => new NistEcdh(NistCurve.P384),
            "ecdh-sha2-nistp521" => new NistEcdh(NistCurve.P521),
            "diffie-hellman-group16-sha512" => ModpDh.Group16(),
            "diffie-hellman-group14-sha256" => ModpDh.Group14(),
            "diffie-hellman-group14-sha1" => ModpDh.Group14Sha1(),
            "diffie-hellman-group1-sha1" => ModpDh.Group1(),
            _ => throw new ArgumentException($"No key exchange is named {name}.", nameof(name)),
        };

    public abstract void Dispose();

    /// <summary>Encodes K as a number (RFC 4253, 5656, 8731).</summary>
    private protected static Secret EncodeNumber(ReadOnlySpan<byte> value)
    {
        value = value.TrimStart((byte)0);
        var sign = !value.IsEmpty && value[0] >= 0x80 ? 1 : 0;
        var encoded = new Secret(sizeof(uint) + sign + value.Length);
        new WireWriter(encoded.Span).Number(value);
        return encoded;
    }

    /// <summary>Encodes K as a string, whose length does not depend on K (RFC 9941, 10042).</summary>
    private protected static Secret EncodeString(ReadOnlySpan<byte> value)
    {
        var encoded = new Secret(sizeof(uint) + value.Length);
        new WireWriter(encoded.Span).String(value);
        return encoded;
    }
}
