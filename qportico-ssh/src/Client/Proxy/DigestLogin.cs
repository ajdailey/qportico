using System.Globalization;
using System.Text;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>Answers one challenge of HTTP Digest, for one request after the other.</summary>
/// <param name="challenge">The challenge.</param>
internal sealed class DigestLogin(DigestChallenge challenge)
{
    private const int _nonceBytes = 16;
    private int _count;

    internal DigestChallenge Challenge => challenge;

    /// <summary>Our random number. A test sets that of an example.</summary>
    internal string ClientNonce { get; init; } =
        Convert.ToHexStringLower(RandomBytes.Create(_nonceBytes));

    /// <summary>Makes the login for the next request.</summary>
    /// <param name="user">The user name.</param>
    /// <param name="password">The password.</param>
    /// <param name="method">The method of the request.</param>
    /// <param name="uri">Its target.</param>
    internal DigestAnswer Answer(string user, SecretText password, string method, string uri)
    {
        var count = (++_count).ToString("x8", CultureInfo.InvariantCulture);
        var name = Encoding.UTF8.GetBytes(user);
        byte[] userAndRealm = [.. name, (byte)':', .. Bytes(challenge.Realm)];
        using var key = Key([.. userAndRealm, (byte)':'], password);
        var nonces = $"{challenge.Nonce}:{count}:{ClientNonce}:auth:";
        using var response = HttpDigest.OfSecret(
            challenge.Hash,
            key,
            Bytes(nonces + HashOf($"{method}:{uri}"))
        );
        var start =
            $"{DigestChallenge.Scheme} {User(user, userAndRealm)}, realm={Quote(challenge.Realm)}, "
            + $"nonce={Quote(challenge.Nonce)}, uri={Quote(uri)}, cnonce={Quote(ClientNonce)}, "
            + $"nc={count}, qop=auth"
            + (challenge.Algorithm is { } algorithm ? $", algorithm={algorithm}" : "")
            + (challenge.Opaque is { } opaque ? $", opaque={Quote(opaque)}" : "")
            + (challenge.HashesUser ? ", userhash=true" : "")
            + ", response=\"";
#pragma warning disable CA2000 // The answer owns both.
        var header = new Secret(start.Length + response.Length + 1);
        Bytes(start).CopyTo(header.Span);
        response.Span.CopyTo(header.Span[start.Length..]);
        header.Span[^1] = (byte)'"';
        return new(
            header,
            HttpDigest.OfSecret(challenge.Hash, key, Bytes(nonces + HashOf($":{uri}"))),
            count,
            ClientNonce
        );
#pragma warning restore CA2000
    }

    /// <summary>The hash of A1 (RFC 7616 Sec 3.4.2).</summary>
    private Secret Key(ReadOnlySpan<byte> userAndRealm, SecretText password)
    {
        var plain = HttpDigest.OfPassword(challenge.Hash, userAndRealm, password);
        if (!challenge.IsSession)
        {
            return plain;
        }
        using (plain)
        {
            return HttpDigest.OfSecret(
                challenge.Hash,
                plain,
                Bytes($"{challenge.Nonce}:{ClientNonce}")
            );
        }
    }

    private string User(string user, byte[] userAndRealm) =>
        challenge.HashesUser ? $"username=\"{HashOf(userAndRealm)}\""
        : user.All(char.IsAscii) ? $"username={Quote(user)}"
        : $"username*=UTF-8''{Uri.EscapeDataString(user)}";

    private string HashOf(string text) => HashOf(Bytes(text));

    /// <summary>For what is no secret.</summary>
    private string HashOf(byte[] text)
    {
        using var hash = HttpDigest.Of(challenge.Hash, text);
        return Encoding.ASCII.GetString(hash.Span);
    }

    /// <summary>The texts of the proxy have one character for each byte, and go back as the same bytes.</summary>
    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);

    private static string Quote(string text) =>
        $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}

/// <summary>The login for one request, and what the proxy can prove itself with.</summary>
/// <param name="header">The value of <c>Proxy-Authorization</c>. Whoever reads it can try passwords on it.</param>
/// <param name="proof">The <c>rspauth</c> of a proxy that knows the password.</param>
/// <param name="count">The number of the request.</param>
/// <param name="clientNonce">Our random number.</param>
internal sealed class DigestAnswer(Secret header, Secret proof, string count, string clientNonce)
    : IDisposable
{
    private const string _proofName = "rspauth";

    internal Secret Header => header;

    public void Dispose()
    {
        header.Dispose();
        proof.Dispose();
    }

    /// <summary>
    /// Checks a line <c>Proxy-Authentication-Info</c>. A proxy need not send a proof, so a damaged line without one
    /// is worth as much as no line.
    /// </summary>
    /// <param name="value">The line without its name.</param>
    /// <returns>False when the line is damaged and names no proof.</returns>
    /// <exception cref="ProxyProofException">The proof is wrong or damaged.</exception>
    internal bool Check(string value)
    {
        if (HttpChallenges.ReadParameters(value) is not { } values)
        {
            return value.Contains(_proofName, StringComparison.OrdinalIgnoreCase)
                ? throw new ProxyProofException("The proxy's proof cannot be read.")
                : false;
        }
        if (
            values.TryGetValue(_proofName, out var shown)
            && !(
                HttpDigest.Matches(proof, shown)
                && values.GetValueOrDefault("qop", "auth") == "auth"
                && values.GetValueOrDefault("cnonce", clientNonce) == clientNonce
                && values.GetValueOrDefault("nc", count) == count
            )
        )
        {
            throw new ProxyProofException("The proxy's proof that it knows the password is wrong.");
        }
        return true;
    }
}

/// <summary>The proxy did not prove that it knows the password, although it tried to.</summary>
internal sealed class ProxyProofException(string message) : ProtocolException(message);
