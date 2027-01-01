using System.Security.Cryptography;
using Org.BouncyCastle.Math.EC.Rfc7748;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>An X25519 key pair (RFC 7748), alone or as the classical half of a hybrid.</summary>
internal sealed class X25519Key : IDisposable
{
    internal const int Size = X25519.PointSize;

    private readonly Secret _private = new(X25519.ScalarSize);

    internal X25519Key()
    {
        try
        {
            RandomNumberGenerator.Fill(_private.Span);
            X25519.GeneratePublicKey(_private.Span, PublicValue);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Uses a given private key, for known answers.</summary>
    internal X25519Key(ReadOnlySpan<byte> privateKey)
    {
        try
        {
            privateKey.CopyTo(_private.Span);
            X25519.GeneratePublicKey(_private.Span, PublicValue);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal byte[] PublicValue { get; } = new byte[Size];

    /// <summary>Computes the 32 bytes both sides share.</summary>
    /// <exception cref="ProtocolException">
    /// The length is wrong, or the value forces the result to zero (RFC 8731 Sec 3).
    /// </exception>
    internal Secret Agree(ReadOnlySpan<byte> hostValue)
    {
        if (hostValue.Length != Size)
        {
            throw new ProtocolException($"The host's X25519 value has {hostValue.Length} bytes.");
        }
        var shared = new Secret(Size);
        try
        {
            X25519.ScalarMult(_private.Span, hostValue, shared.Span);
            return CryptographicOperations.FixedTimeEquals(shared.Span, new byte[Size])
                ? throw new ProtocolException("The host's X25519 value has a low order.")
                : shared;
        }
        catch
        {
            shared.Dispose();
            throw;
        }
    }

    public void Dispose() => _private.Dispose();
}

/// <summary>The key exchange <c>curve25519-sha256</c> (RFC 8731).</summary>
internal sealed class Curve25519(X25519Key key) : KeyAgreement(HashAlgorithmName.SHA256)
{
    internal Curve25519()
#pragma warning disable CA2000 // Dispose of the key agreement disposes the key.
        : this(new X25519Key()) { }
#pragma warning restore CA2000

    internal override ReadOnlyMemory<byte> PublicValue => key.PublicValue;

    internal override Secret Agree(ReadOnlySpan<byte> hostValue)
    {
        using var shared = key.Agree(hostValue);
        return EncodeNumber(shared.Span);
    }

    public override void Dispose() => key.Dispose();
}
