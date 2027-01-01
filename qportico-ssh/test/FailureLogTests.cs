using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests;

public sealed class FailureLogTests
{
    /// <summary>The caller logs the exception it gets, so its text here would be a second one.</summary>
    [Fact]
    public async Task A_failed_login_leaves_the_log_to_the_caller()
    {
        using var folder = new TemporaryFolder();
        var known = folder.File("known_hosts");
        File.WriteAllText(known, "");
        var log = new TestLog();
        await using var workers = new TestWorkers(log);
        await using var host = new ManagedHost();

        var e = await Assert.ThrowsAsync<SshException>(() =>
            new SshConnector(log, workers.Workers).ConnectAsync(
                new SshTarget("127.0.0.1", "someone", host.Port)
                {
                    Credentials = [new SshPasswordCredential()],
                    KnownHosts = [known],
                    Timeout = TestSettings.Bound,
                },
                new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.No) },
                CancellationToken.None
            )
        );

        Assert.Equal(SshFailure.HostNotTrusted, e.Failure);
        Assert.NotEmpty(log.Lines);
        Assert.Empty(log.Warnings);
        Assert.DoesNotContain(log.Lines, line =>
            line.Contains(e.Message, StringComparison.Ordinal)
        );
    }
}
