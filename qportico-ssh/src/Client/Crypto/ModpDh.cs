using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The finite-field key exchanges (RFC 4253 Sec 8, RFC 8268). BouncyCastle's numbers cannot be
/// cleared; the pair is used once and then left to the garbage collector.
/// </summary>
internal sealed class ModpDh : KeyAgreement
{
    private readonly DHParameters _group;
    private AsymmetricCipherKeyPair? _pair;

    private ModpDh(DHParameters group, HashAlgorithmName hash, BigInteger? privateValue)
        : base(hash)
    {
        _group = group;
        _pair = privateValue is null ? Generate(group) : Restore(group, privateValue);
        PublicValue = ((DHPublicKeyParameters)_pair.Public).Y.ToByteArray();
    }

    /// <summary>The number with its zero byte in front where it needs one.</summary>
    internal override ReadOnlyMemory<byte> PublicValue { get; }

    /// <summary>
    /// Makes a pair in the group of 1024 bits, which RFC 2409 calls the second one. Weak.
    /// </summary>
    /// <param name="privateValue">A given private value, for known answers.</param>
    internal static ModpDh Group1(BigInteger? privateValue = null) =>
        new(DHStandardGroups.rfc2409_1024, HashAlgorithmName.SHA1, privateValue);

    /// <summary>Makes a pair in the group of 2048 bits.</summary>
    /// <param name="privateValue">A given private value, for known answers.</param>
    internal static ModpDh Group14(BigInteger? privateValue = null) =>
        new(DHStandardGroups.rfc3526_2048, HashAlgorithmName.SHA256, privateValue);

    /// <summary>The same group with the older hash. Weak.</summary>
    /// <param name="privateValue">A given private value, for known answers.</param>
    internal static ModpDh Group14Sha1(BigInteger? privateValue = null) =>
        new(DHStandardGroups.rfc3526_2048, HashAlgorithmName.SHA1, privateValue);

    /// <summary>Makes a pair in the group of 4096 bits.</summary>
    /// <param name="privateValue">A given private value, for known answers.</param>
    internal static ModpDh Group16(BigInteger? privateValue = null) =>
        new(DHStandardGroups.rfc3526_4096, HashAlgorithmName.SHA512, privateValue);

    internal override Secret Agree(ReadOnlySpan<byte> hostValue)
    {
        ObjectDisposedException.ThrowIf(_pair is null, this);
        var number = new BigInteger(1, WireReader.Number(hostValue));
        if (
            number.CompareTo(BigInteger.One) <= 0
            || number.CompareTo(_group.P.Subtract(BigInteger.One)) >= 0
        )
        {
            throw new ProtocolException("The host's Diffie-Hellman value is out of range.");
        }
        var agreement = new DHBasicAgreement();
        agreement.Init(_pair.Private);
        using var shared = Secret.Take(
            agreement.CalculateAgreement(Import(number)).ToByteArrayUnsigned()
        );
        return EncodeNumber(shared.Span);
    }

    public override void Dispose() => _pair = null;

    private static AsymmetricCipherKeyPair Generate(DHParameters group)
    {
        var generator = new DHKeyPairGenerator();
        generator.Init(new DHKeyGenerationParameters(Random, group));
        return generator.GenerateKeyPair();
    }

    private static AsymmetricCipherKeyPair Restore(DHParameters group, BigInteger privateValue) =>
        new(
            new DHPublicKeyParameters(group.G.ModPow(privateValue, group.P), group),
            new DHPrivateKeyParameters(privateValue, group)
        );

    private DHPublicKeyParameters Import(BigInteger number)
    {
        try
        {
            return new DHPublicKeyParameters(number, _group);
        }
        catch (ArgumentException e)
        {
            // Not a power of the generator, so no host that follows the rules computed it.
            throw new ProtocolException("The host's Diffie-Hellman value is not in the group.", e);
        }
    }
}
