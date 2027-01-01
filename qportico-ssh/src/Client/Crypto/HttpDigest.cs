using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;
using QPortico.Core.Security;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>The hashes of HTTP Digest, the best first.</summary>
internal enum DigestHash
{
    Sha256,

    /// <summary>SHA-512/256. As strong as SHA-256, but some programs cut a SHA-512 instead.</summary>
    Sha512Of256,

    /// <summary>Broken for signatures. A login needs only that nobody finds the password from the hash.</summary>
    Md5,
}

/// <summary>
/// The hashes a login with HTTP Digest is made of (RFC 7616 Sec 3.4). Each is written in lower-case hexadecimal
/// digits. Whatever holds the password or comes from it is a <see cref="Secret"/>.
/// </summary>
internal static class HttpDigest
{
    /// <summary>The hash of the user name, the realm and the password, which can stand for the password.</summary>
    /// <param name="hash">The hash.</param>
    /// <param name="userAndRealm">Both, with a colon behind each.</param>
    /// <param name="password">The password; it goes in as UTF-8.</param>
    internal static Secret OfPassword(
        DigestHash hash,
        ReadOnlySpan<byte> userAndRealm,
        SecretText password
    )
    {
        using var input = new Secret(
            userAndRealm.Length + Encoding.UTF8.GetByteCount(password.Span)
        );
        userAndRealm.CopyTo(input.Span);
        Encoding.UTF8.GetBytes(password.Span, input.Span[userAndRealm.Length..]);
        return Of(hash, input.Span);
    }

    /// <summary>The hash of a secret, a colon and a text.</summary>
    internal static Secret OfSecret(DigestHash hash, Secret secret, ReadOnlySpan<byte> text)
    {
        using var input = new Secret(secret.Length + 1 + text.Length);
        secret.Span.CopyTo(input.Span);
        input.Span[secret.Length] = (byte)':';
        text.CopyTo(input.Span[(secret.Length + 1)..]);
        return Of(hash, input.Span);
    }

    internal static Secret Of(DigestHash hash, ReadOnlySpan<byte> input)
    {
        using var value = new Secret(
            hash == DigestHash.Md5 ? MD5.HashSizeInBytes : SHA256.HashSizeInBytes
        );
        switch (hash)
        {
            case DigestHash.Sha256:
                SHA256.HashData(input, value.Span);
                break;
            case DigestHash.Sha512Of256:
                var digest = new Sha512tDigest(value.Length * 8);
                digest.BlockUpdate(input);
                // Clears what the digest holds as well.
                digest.DoFinal(value.Span);
                break;
            default:
#pragma warning disable CA5351 // Many proxies have only this one, and the other choice is the password itself.
                MD5.HashData(input, value.Span);
#pragma warning restore CA5351
                break;
        }
        var text = new Secret(value.Length * 2);
        Convert.TryToHexStringLower(value.Span, text.Span, out _);
        return text;
    }

    /// <summary>Whether this computer has the hash. A system in FIPS mode refuses MD5.</summary>
    internal static bool Has(DigestHash hash)
    {
        try
        {
            Of(hash, []).Dispose();
            return true;
        }
        catch (CryptographicException)
        {
            // The answer itself: the login is then one we do not have, and the user reads that.
            return false;
        }
    }

    /// <summary>Compares a hash with one in hexadecimal digits of either case.</summary>
    internal static bool Matches(Secret expected, string shown) =>
        CryptographicOperations.FixedTimeEquals(
            expected.Span,
            Encoding.Latin1.GetBytes(shown.ToLowerInvariant())
        );
}
