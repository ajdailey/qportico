using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

public sealed class OpenSshPemKeyTests() : OpenSshPemKeyContract(Subject.Own);

/// <summary>Logins with key files in the older PEM formats.</summary>
public abstract class OpenSshPemKeyContract : SshContract
{
    private protected OpenSshPemKeyContract(Subject subject)
        : base(subject) { }

    [Theory]
    [InlineData("rsa", "2048", "PEM")]
    [InlineData("rsa", "2048", "PKCS8")]
    [InlineData("ecdsa", "256", "PEM")]
    [InlineData("ecdsa", "384", "PEM")]
    [InlineData("ecdsa", "521", "PEM")]
    [InlineData("ecdsa", "521", "PKCS8")]
    public async Task Files_of_ssh_keygen_log_in(string type, string bits, string format)
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        foreach (var passphrase in (string[])["", PemFiles.Passphrase])
        {
            var path = Folder.File(passphrase.Length == 0 ? "plain" : "encrypted");
            await Tool.RunAsync(
                "ssh-keygen",
                ["-q", "-t", type, "-b", bits, "-m", format, "-N", passphrase, "-f", path]
            );
            Assert.DoesNotContain("OPENSSH", File.ReadAllText(path));
            await host.AcceptAsync(File.ReadAllText(path + ".pub"));
            var questions = new Questions { Passphrases = [passphrase] };

            await using var connection = await Connector.ConnectAsync(
                host.Target(KnownHosts, new SshKeyFileCredential(path)),
                questions,
                CancellationToken.None
            );

            Assert.Equal(passphrase.Length == 0 ? [] : ["passphrase 1 encrypted"], questions.Asked);
        }
    }

    /// <summary>
    /// What the <c>ssh-keygen</c> of macOS writes for about half of all P-521 keys: the zero byte in
    /// front of the private number is missing. A new key shows it only by chance.
    /// </summary>
    [Theory]
    [InlineData("nistP256", "sec1")]
    [InlineData("nistP384", "pkcs8")]
    [InlineData("nistP521", "sec1")]
    [InlineData("nistP521", "pkcs8")]
    [InlineData("nistP521", "sec1 encrypted")]
    [InlineData("nistP521", "pkcs8 encrypted")]
    public async Task A_file_with_a_short_private_number_logs_in(string curve, string format)
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var number = EcFiles.Number(curve, zeros: 1);
        var point = EcFiles.Point(curve, number);
        var name = curve.ToLowerInvariant();
        File.WriteAllText(
            Folder.File("key"),
            EcFiles.Write(curve, number[1..], point, format, isExplicit: true)
        );
        var publicKey = SshBlob.Join(
            Encoding.ASCII.GetBytes("ecdsa-sha2-" + name),
            Encoding.ASCII.GetBytes(name),
            point
        );
        await host.AcceptAsync($"ecdsa-sha2-{name} {Convert.ToBase64String(publicKey)}");

        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(Folder.File("key"))),
            new Questions { Passphrases = [PemFiles.Passphrase] },
            CancellationToken.None
        );
    }

    /// <summary><c>ssh-keygen</c> does not write Ed25519 keys in this format.</summary>
    [Theory]
    [InlineData("pkcs8")]
    [InlineData("pkcs8 pkcs12")]
    public async Task An_Ed25519_file_logs_in(string format)
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var (text, publicKey) = PemFiles.Create("ed25519", format);
        File.WriteAllText(Folder.File("key"), text);
        await host.AcceptAsync("ssh-ed25519 " + Convert.ToBase64String(publicKey));

        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(Folder.File("key"))),
            new Questions { Passphrases = [PemFiles.Passphrase] },
            CancellationToken.None
        );
    }
}
