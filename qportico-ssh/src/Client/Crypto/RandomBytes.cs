using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>Random bytes for code outside this namespace, which names no system cryptography.</summary>
internal static class RandomBytes
{
    internal static byte[] Create(int count) => RandomNumberGenerator.GetBytes(count);
}
