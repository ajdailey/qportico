using System.Security.Cryptography;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A private key is in memory only while its own method has its turn.</summary>
public sealed class KeyAtRestTests : IDisposable
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";
    private const string _certified = "ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private readonly TemporaryFolder _folder = new();
    private readonly TestKey _authority = TestKey.Ecdsa();

    private string KeyPath => _folder.File("key");

    public void Dispose()
    {
        _authority.Dispose();
        _folder.Dispose();
    }

    /// <summary>
    /// A host that stops taking keys has the user asked for a password meanwhile. No private key waits in memory
    /// for that long, and the plain one is still offered when the host takes keys again.
    /// </summary>
    [Theory]
    [InlineData("pkcs8", false)]
    [InlineData("pkcs8", true)]
    [InlineData("pkcs8 aes", true)]
    public async Task No_private_key_stays_while_another_method_has_its_turn(
        string format,
        bool afterSignature
    )
    {
        var (text, publicKey) = PemFiles.Create("nistP256", format);
        KeyFiles.Write(KeyPath, text);
        File.WriteAllText(KeyPath + ".pub", PublicKey.Parse(publicKey).Line);
        var certificate = new MockCertificate(publicKey, _authority) { Role = 1 };
        File.WriteAllText(KeyPath + "-cert.pub", certificate.Line());
        using var pem = ECDsa.Create();
        pem.ImportFromPem(PemFiles.Create("nistP256", "pkcs8").Text);
        var number = pem.ExportParameters(true).D!;
        SecretWatch? watch = null;
        int[] held = [-1, -1];
        await using var scene = new LoginScene
        {
            Credentials = [new SshKeyFileCredential(KeyPath), new SshPasswordCredential()],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Passphrases = [PemFiles.Passphrase],
                Password = _ =>
                {
                    held[1] = Held();
                    return Questions.TypedAsync("right");
                },
            },
        };
        watch = scene.Watch();
        using var watching = watch;
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        var query = await scene.ReadQueryAsync();
        Assert.Equal(_certified, query.Algorithm);
        if (afterSignature)
        {
            await scene.AcceptKeyAsync(query);
            await scene.ReadSignedAsync();
            held[0] = Held();
        }
        await scene.RefuseAsync(LoginScene.Password);
        Assert.Equal("right", (await scene.ReadAsync()).Password);
        Assert.Equal(0, held[1]);
        // The search finds the key while it is there.
        Assert.NotEqual(0, held[0]);

        await scene.AcceptPartAsync(LoginScene.PublicKey);
        var plain = await scene.ReadQueryAsync();
        Assert.Equal(_ecdsa, plain.Algorithm);
        Assert.Equal(publicKey, plain.Key);
        await scene.AcceptKeyAsync(plain);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        int Held() => watch!.Made.Count(array => array.AsSpan().IndexOf(number) >= 0);
    }

    /// <summary>
    /// An RSA key has a second algorithm left when the host refuses the first. The key is gone by then, so the
    /// file starts anew instead of signing without one, and goes on with the algorithm that was not refused.
    /// </summary>
    [Fact]
    public async Task An_RSA_key_with_an_algorithm_left_starts_anew()
    {
        KeyFiles.Write(KeyPath, PemFiles.Create("rsa", "pkcs8").Text);
        await using var scene = new LoginScene
        {
            Credentials = [new SshKeyFileCredential(KeyPath), new SshPasswordCredential()],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Password = _ => Questions.TypedAsync("right"),
            },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        var first = await scene.ReadQueryAsync();
        await scene.AcceptKeyAsync(first);
        await scene.ReadSignedAsync();
        await scene.RefuseAsync(LoginScene.Password);
        Assert.Equal("right", (await scene.ReadAsync()).Password);
        await scene.AcceptPartAsync(LoginScene.PublicKey);

        var again = await scene.ReadQueryAsync();
        Assert.Equal(("rsa-sha2-512", "rsa-sha2-256"), (first.Algorithm, again.Algorithm));
        await scene.AcceptKeyAsync(again);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
    }
}
