using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>What a host shows of itself: its key, alone or in a certificate.</summary>
/// <param name="Key">The key it has to sign with; the certified one.</param>
/// <param name="Certificate">The certificate; its own signature is not verified. Null for a plain key.</param>
internal sealed record HostIdentity(PublicKey Key, Certificate? Certificate = null)
{
    /// <summary>What the host has sent.</summary>
    internal ReadOnlyMemory<byte> Blob => Certificate?.Blob ?? Key.Blob;

    /// <summary>Reads what the algorithm calls for: a certificate for the name of one, else a plain key.</summary>
    /// <param name="blob">What the host has sent.</param>
    /// <param name="algorithm">The negotiated algorithm of the host key.</param>
    /// <param name="leastRsaBits">The least size of an RSA key.</param>
    /// <exception cref="ShortKeyException">An RSA key is shorter than that.</exception>
    /// <exception cref="ProtocolException">It is damaged, or something else than agreed.</exception>
    internal static HostIdentity Parse(ReadOnlySpan<byte> blob, string algorithm, int leastRsaBits)
    {
        if (!Certificate.IsName(algorithm))
        {
            return new HostIdentity(PublicKey.Parse(blob, leastRsaBits));
        }
        var certificate = Certificate.Parse(blob, leastRsaBits);
        return certificate.Key is { } key
            ? new HostIdentity(key, certificate)
            : throw new ProtocolException(
                $"A host cannot use a key of the type {certificate.KeyType}."
            );
    }
}
