using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>What the tests against one OpenSSH server share.</summary>
public abstract class OpenSshHostTests : SshContract
{
    private protected OpenSshHostTests(Subject subject)
        : base(subject) { }

    private protected Task<OpenSshHost> StartAsync(params string[] options)
    {
        OpenSshHost.SkipWhereMissing();
        return OpenSshHost.StartAsync(Folder.File("host"), options);
    }

    private protected SshTarget Target(OpenSshHost host) =>
        host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile));

    private protected Task<ISshConnection> ConnectAsync(SshTarget target) =>
        Connector.ConnectAsync(
            target,
            new Questions { Passphrases = [OpenSshHost.Passphrase] },
            CancellationToken.None
        );
}
