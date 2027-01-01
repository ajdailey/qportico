using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Signatures an agent or a signer returns.</summary>
public sealed class OutsideSignatureTests
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";
    private const string _sk = "sk-ssh-ed25519@openssh.com";

    /// <summary>Such programs often put a zero in front of each number, which a host can refuse.</summary>
    [Fact]
    public void Zeros_in_front_of_the_numbers_are_taken_away()
    {
        using var key = TestKey.Ecdsa();
        var data = "data"u8.ToArray();
        var right = key.Sign(_ecdsa, data);
        var reader = new WireReader(right);
        reader.ReadName();
        var numbers = new WireReader(reader.ReadString());
        var padded = KeyBlobs.Signature(
            _ecdsa,
            Wired.Strings([0, 0, .. numbers.ReadNumber()], [0, 0, .. numbers.ReadNumber()])
        );

        Assert.Equal(right, Take(key, _ecdsa, data, padded));
        Assert.Equal(right, Take(key, _ecdsa, data, right));
    }

    /// <summary>
    /// The signature of this key over this data starts with a zero byte, as one of 256 does. Some programs
    /// drop the zero, and hosts exist that then refuse it (RFC 8332 Sec 3).
    /// </summary>
    [Fact]
    public async Task An_RSA_signature_has_the_length_of_the_key()
    {
        const string algorithm = "rsa-sha2-256";
        using var folder = new TemporaryFolder();
        var file = Vectors.Load("key_files")[2].Text("file");
        using var text = await KeyFiles.ReadTextAsync(folder, file);
        using var key = KeyReader.Read(text).Open!;
        var data = BitConverter.GetBytes(119);
        var right = key.Sign(algorithm, data);
        var reader = new WireReader(right);
        reader.ReadName();
        var value = reader.ReadString();
        Assert.Equal(0, value[0]);

        var cut = KeyBlobs.Signature(algorithm, value[1..].ToArray());

        Assert.Equal(right, Take(right));
        Assert.Equal(right, Take(cut));

        byte[] Take(byte[] signature) =>
            OutsideSignature.Take(key.PublicKey, algorithm, data, signature, allowSha1: false);
    }

    [Fact]
    public void A_wrong_signature_is_refused()
    {
        using var key = TestKey.Ecdsa();
        using var other = TestKey.Ecdsa();
        var data = "data"u8.ToArray();

        Refuses(key, _ecdsa, other.Sign(_ecdsa, data));
        Refuses(key, _ecdsa, key.Sign(_ecdsa, [1]));
        Refuses(key, "ecdsa-sha2-nistp384", key.Sign(_ecdsa, data));
        Refuses(key, _ecdsa, []);
        Refuses(key, _ecdsa, new byte[WireLimits.Signature + 1]);
        Refuses(key, _ecdsa, [.. key.Sign(_ecdsa, data), 0]);

        void Refuses(TestKey made, string algorithm, byte[] signature) =>
            Assert.Throws<ProtocolException>(() => Take(made, algorithm, data, signature));
    }

    [Fact]
    public void SHA_1_counts_only_where_the_user_allows_it()
    {
        using var key = TestKey.Rsa();
        var signature = key.Sign("ssh-rsa", [1]);
        var parsed = PublicKey.Parse(key.Blob);

        Assert.Throws<ProtocolException>(() =>
            OutsideSignature.Take(parsed, "ssh-rsa", [1], signature, allowSha1: false)
        );
        Assert.Equal(
            signature,
            OutsideSignature.Take(parsed, "ssh-rsa", [1], signature, allowSha1: true)
        );
    }

    /// <summary>We cannot verify it, as the host can; its name and size are looked at.</summary>
    [Fact]
    public void A_signature_of_a_hardware_key_passes_with_the_right_name()
    {
        byte[] right =
        [
            .. Wired.Strings(Encoding.ASCII.GetBytes(_sk), new byte[64]),
            1,
            0,
            0,
            0,
            9,
        ];

        Assert.Equal(right, OutsideSignature.Take(null, _sk, [1], right, allowSha1: false));

        Assert.Throws<ProtocolException>(() =>
            OutsideSignature.Take(null, "sk-other@openssh.com", [1], right, allowSha1: false)
        );
        Assert.Throws<ProtocolException>(() =>
            OutsideSignature.Take(
                null,
                _sk,
                [1],
                [.. right, .. new byte[WireLimits.Signature]],
                allowSha1: false
            )
        );
    }

    private static byte[] Take(TestKey key, string algorithm, byte[] data, byte[] signature) =>
        OutsideSignature.Take(PublicKey.Parse(key.Blob), algorithm, data, signature, false);
}
