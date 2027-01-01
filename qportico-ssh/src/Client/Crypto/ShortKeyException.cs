using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>An RSA key has fewer bits than the caller accepts; the rest of its numbers is fine.</summary>
internal sealed class ShortKeyException(int bits)
    : ProtocolException($"An RSA key has {bits} bits.")
{
    internal int Bits { get; } = bits;
}
