using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The key of a file, or two when another one lies beside it. The certificates for a key go before the key
/// itself, which follows when the host refuses them.
/// </summary>
/// <param name="file">The file.</param>
/// <param name="ring">Owns the private key.</param>
/// <param name="certificates">Those that the user names, besides the one that lies beside the file.</param>
/// <param name="log">Learns why a key does not sign.</param>
internal sealed class FileKeys(
    KeyFile file,
    KeyRing ring,
    NamedCertificates certificates,
    IClientLog log
) : IKeySource
{
    private PrivateKey? _key;

    /// <summary>What follows for the same key when the host refuses the last one; the key itself comes last.</summary>
    private readonly Queue<OfferedKey> _waiting = [];

    public async Task<OfferedKey?> OfferAsync()
    {
        if (_waiting.TryDequeue(out var next))
        {
            return next;
        }
        if (await file.OfferAsync().ConfigureAwait(false) is not { } key)
        {
            return null;
        }
        // KeyLogins drops one that is named and lies beside the file.
        var named = await certificates.ForAsync(key.Blob).ConfigureAwait(false);
        foreach (var certificate in named.Prepend(file.CertificateFor(key)).OfType<Certificate>())
        {
            _waiting.Enqueue(new OfferedKey(certificate));
        }
        _waiting.Enqueue(new OfferedKey(key));
        return _waiting.Dequeue();
    }

    public async Task<byte[]?> SignAsync(string algorithm, ReadOnlyMemory<byte> data)
    {
        _key ??= await file.UnlockAsync().ConfigureAwait(false);
        try
        {
            return _key?.Sign(algorithm, data.Span);
        }
        catch (CryptographicException e)
        {
            log.Warning($"A key could not sign: {ShownText.Of(e.Message)}");
            return null;
        }
    }

    public bool Rest()
    {
        if (_key is not null)
        {
            ring.Remove(_key);
            _key = null;
            file.Restart();
        }
        else if (!file.Forget())
        {
            return false;
        }
        _waiting.Clear();
        return true;
    }

    public void Release(bool refused)
    {
        if (refused && _waiting.Count > 0)
        {
            // The key stays unlocked for its own turn.
            return;
        }
        _waiting.Clear();
        if (_key is not null)
        {
            ring.Remove(_key);
            _key = null;
        }
        else if (refused)
        {
            file.Refused();
        }
    }
}
