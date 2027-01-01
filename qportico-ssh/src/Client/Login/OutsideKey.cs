using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>A public key or certificate of an agent or a signer.</summary>
internal sealed class OutsideKey
{
    /// <summary>
    /// The keys on a security token. We cannot verify their signatures, and pass them on unread.
    /// </summary>
    private static readonly string[] _tokenTypes =
    [
        "sk-ssh-ed25519@openssh.com",
        "sk-ecdsa-sha2-nistp256@openssh.com",
    ];

    /// <summary>The most characters kept of a user in a certificate.</summary>
    private const int _longestUser = 256;

    /// <summary>What a signature is verified with; null when we cannot.</summary>
    private readonly PublicKey? _key;

    private OutsideKey(OfferedKey offered, PublicKey? key, ReadOnlyMemory<byte> plain)
    {
        (Offered, _key) = (offered, key);
        Name = new SshKeyName(offered.Type, PublicKey.FingerprintOf(plain.Span));
        Pair = Convert.ToBase64String(plain.Span);
        AgentBlob = offered.Blob;
    }

    /// <summary>What the host is asked about.</summary>
    internal OfferedKey Offered { get; }

    /// <summary>The key for the user; a certificate has that of its key.</summary>
    internal SshKeyName Name { get; }

    /// <summary>What an agent is asked to sign with: a certificate it does not have is offered for its key.</summary>
    internal ReadOnlyMemory<byte> AgentBlob { get; private init; }

    internal bool IsRsa => _key?.IsRsa ?? false;

    internal bool IsCertificate => Offered.IsCertificate;

    /// <summary>For the user; null for a plain key.</summary>
    internal SshAgentCertificate? Certificate { get; private init; }

    /// <summary>The same for a plain key and each certificate for it.</summary>
    internal string Pair { get; }

    /// <summary>Reads a key or a certificate.</summary>
    /// <param name="blob">Its SSH encoding.</param>
    /// <param name="now">The time, for the validity of a certificate.</param>
    /// <exception cref="ProtocolException">
    /// It is damaged, too short or of a type we do not use, or a certificate that logs no user in now.
    /// </exception>
    internal static OutsideKey Read(ReadOnlyMemory<byte> blob, DateTimeOffset now)
    {
        // The program could change its own.
        blob =
            blob.Length <= WireLimits.Certificate
                ? blob.ToArray()
                : throw new ProtocolException($"A public key has {blob.Length} bytes.");
        var type = new WireReader(blob.Span).ReadName();
        if (Crypto.Certificate.IsName(type))
        {
            var certificate = Crypto.Certificate.Parse(blob.Span);
            certificate.RequireUser(now);
            return new OutsideKey(new OfferedKey(certificate), certificate.Key, certificate.KeyBlob)
            {
                Certificate = new SshAgentCertificate(
                    certificate.Identifier,
                    [
                        .. certificate.Principals.Select(name =>
                            WireReader.CleanLine(Encoding.UTF8.GetString(name.Span), _longestUser)
                        ),
                    ]
                ),
            };
        }
        if (!_tokenTypes.Contains(type))
        {
            var key = PublicKey.Parse(blob.Span);
            return new OutsideKey(new OfferedKey(key), key, key.Blob);
        }
        return blob.Length <= WireLimits.PublicKey
            ? new OutsideKey(new OfferedKey(type, blob), null, blob)
            : throw new ProtocolException($"A public key has {blob.Length} bytes.");
    }

    /// <summary>Offers a certificate for this plain key, which signs.</summary>
    internal OutsideKey With(Certificate certificate) =>
        new(new OfferedKey(certificate), _key, Offered.Blob) { AgentBlob = AgentBlob };

    /// <summary>
    /// Checks a signature by this key. See <see cref="OutsideSignature.Take"/>. In a login the host has accepted
    /// the algorithm, and SHA-1 is asked for only where the user allows it.
    /// </summary>
    /// <exception cref="ProtocolException">It is not the one asked for.</exception>
    internal byte[] Check(
        string algorithm,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signature,
        bool allowSha1 = true
    ) => OutsideSignature.Take(_key, algorithm, data, signature, allowSha1);
}
