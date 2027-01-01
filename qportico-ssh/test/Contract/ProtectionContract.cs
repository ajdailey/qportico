using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

/// <summary>
/// The server in this process has no hybrid key exchange; the tests against OpenSSH cover one.
/// </summary>
public abstract class ProtectionContract(Subject subject) : SshContract(subject)
{
    [Fact]
    public async Task A_classical_key_exchange_is_reported()
    {
        await using var host = CreateHost();

        await using var connection = await ConnectAsync(host);

        Assert.Contains(connection.Protection.KeyExchange, host.KeyExchanges);
        Assert.Contains("aes", connection.Protection.Cipher, StringComparison.Ordinal);
        Assert.Equal(KeyExchangeProtection.Classical, connection.Protection.Level);
        Assert.Equal(host.Fingerprint, connection.Protection.HostKey.Fingerprint);
    }

    [Fact]
    public async Task A_required_hybrid_key_exchange_refuses_a_classical_host_before_any_question()
    {
        await using var host = CreateHost();
        var target = Target(host, new SshPasswordCredential()) with
        {
            Required = KeyExchangeProtection.HybridPostQuantum,
        };
        File.Delete(KnownHosts);
        var questions = new Questions { Passwords = ["right"] };

        await FailAsync(target, questions, SshFailure.ProtectionTooWeak);

        Assert.Empty(questions.Asked);
        Assert.Empty(host.Passwords);
    }
}
