using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>What is cleared, and when.</summary>
public sealed class SecretTests
{
    [Fact]
    public void A_secret_is_zero_after_dispose_and_never_shows()
    {
        var secret = new Secret([1, 2, 3]);
        var bytes = secret.Array;
        Assert.Equal("(secret)", secret.ToString());

        secret.Dispose();

        Assert.Equal(new byte[3], bytes);
        Assert.Throws<ObjectDisposedException>(() => secret.Array);
        Assert.Throws<ObjectDisposedException>(() => secret.Span.Length);
        secret.Dispose();
    }

    [Fact]
    public void An_array_from_a_library_is_cleared_once_it_is_copied()
    {
        byte[] theirs = [1, 2, 3];
        using var secret = Secret.Take(theirs);

        Assert.Equal([1, 2, 3], secret.Array);
        Assert.Equal(new byte[3], theirs);
    }

    [Theory]
    [InlineData("curve25519-sha256", 1)]
    [InlineData("mlkem768x25519-sha256", 1)]
    [InlineData("sntrup761x25519-sha512", 1)]
    public void A_key_agreement_clears_its_x25519_key(string name, int secrets)
    {
        var agreement = KeyAgreement.Create(name);
        CheckCleared(agreement, secrets);
    }

    [Theory]
    [InlineData("diffie-hellman-group14-sha256")]
    [InlineData("ecdh-sha2-nistp256")]
    [InlineData("mlkem768x25519-sha256")]
    [InlineData("sntrup761x25519-sha512")]
    [InlineData("curve25519-sha256")]
    public void A_key_agreement_cannot_be_used_after_dispose(string name)
    {
        using var host = KeyAgreement.Create(name);
        var agreement = KeyAgreement.Create(name);
        agreement.Dispose();

        // A hybrid host answers with a ciphertext instead of a public key.
        var value =
            name.StartsWith("mlkem", StringComparison.Ordinal)
                ? [.. new byte[1_088], .. host.PublicValue.Span[^32..]]
            : name.StartsWith("sntrup", StringComparison.Ordinal)
                ? [.. new byte[1_039], .. host.PublicValue.Span[^32..]]
            : host.PublicValue.ToArray();
        Assert.Throws<ObjectDisposedException>(() => agreement.Agree(value));
    }

    [Theory]
    [InlineData("aes256-gcm@openssh.com", 1)]
    [InlineData("aes256-ctr hmac-sha2-256", 3)]
    [InlineData("aes256-cbc hmac-sha1", 1)]
    [InlineData("3des-cbc hmac-sha1", 1)]
    [InlineData("aes256-ctr hmac-sha2-256-etm@openssh.com", 3)]
    public void A_cipher_clears_its_nonce_and_its_stream(string names, int secrets)
    {
        var cipher = CipherCases.Create(names);
        cipher.Send(0, new byte[5_000]);
        CheckCleared(cipher, secrets);
    }

    /// <summary>Follows every secret, also those a method holds only while it runs.</summary>
    [Fact]
    public void No_method_leaves_a_secret_behind()
    {
        var made = new List<Secret>();
        Secret.Made = made.Add;
        try
        {
            UseEverything();
        }
        finally
        {
            Secret.Made = null;
        }

        Assert.True(made.Count > 30);
        Assert.All(made, secret => Assert.Throws<ObjectDisposedException>(() => secret.Array));
    }

    private static void UseEverything()
    {
        foreach (
            var name in new[]
            {
                "curve25519-sha256",
                "ecdh-sha2-nistp384",
                "diffie-hellman-group14-sha256",
                "diffie-hellman-group1-sha1",
            }
        )
        {
            using var host = KeyAgreement.Create(name);
            using var ours = KeyAgreement.Create(name);
            using var shared = ours.Agree(host.PublicValue.Span);
            var keys = new KeyDerivation(ours.Hash, shared, new byte[32], new byte[32]);
            PacketCiphers.Create("aes256-ctr", "hmac-sha2-256", keys, toHost: true).Dispose();
            PacketCiphers.Create("3des-cbc", "hmac-sha1", keys, toHost: true).Dispose();
            PacketCiphers.Create("aes256-gcm@openssh.com", null, keys, toHost: true).Dispose();
            PacketCiphers.Create("chacha20-poly1305@openssh.com", null, keys, true).Dispose();
        }
        using (var kem = new MlKem768())
        using (var hybrid = new HybridKem(kem, HashAlgorithmName.SHA256))
        using (var host = new X25519Key())
        {
            hybrid.Agree([.. new byte[1_088], .. host.PublicValue]).Dispose();
        }
        // A value the host may not send, found only after the secret was computed.
        using var key = new X25519Key();
        Assert.Throws<ProtocolException>(() => key.Agree(new byte[32]));
    }

    private static void CheckCleared(IDisposable owner, int count)
    {
        var arrays = SecretWatch.Held(owner, []).Select(secret => secret.Array).ToList();
        Assert.Equal(count, arrays.Count);
        Assert.All(arrays, bytes => Assert.Contains(bytes, each => each != 0));

        owner.Dispose();

        Assert.All(arrays, bytes => Assert.All(bytes, each => Assert.Equal(0, each)));
    }
}
