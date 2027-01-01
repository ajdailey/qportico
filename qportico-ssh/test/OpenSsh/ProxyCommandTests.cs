using System.Globalization;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Real servers behind a program.</summary>
public sealed class ProxyCommandTests() : SshContract(Subject.Own)
{
    private SshTarget Through(OpenSshHost host, string knownHosts, params string[] more) =>
        host.Target(knownHosts, new SshKeyFileCredential(host.KeyFile)) with
        {
            Route = ProgramRunTests.Program(
                Folder,
                ["relay", host.Port.ToString(CultureInfo.InvariantCulture), .. more]
            ),
        };

    private static Questions User() =>
        new() { Passphrases = [OpenSshHost.Passphrase, OpenSshHost.Passphrase] };

    [Fact]
    public async Task A_long_transfer_through_a_program_loses_nothing()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"), "RekeyLimit 1M");
        var questions = User();
        await using var connection = await Connector.ConnectAsync(
            Through(host, KnownHosts),
            questions,
            CancellationToken.None
        );
        await using (
            var command = await connection.StartCommandAsync("cat", CancellationToken.None)
        )
        {
            await LongTransfer.RunAsync(command);
        }

        Assert.Equal("two\n", await connection.RunAsync("echo two"));
        Assert.Single(questions.Programs);
    }

    [Fact]
    public async Task A_program_leads_to_the_jump_host()
    {
        OpenSshHost.SkipWhereMissing();
        await using var jump = await OpenSshHost.StartAsync(Folder.File("jump"));
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var first = Through(jump, Folder.File("jump_hosts"));
        var questions = User();

        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                Route = new SshJump(first),
            },
            questions,
            CancellationToken.None
        );

        Assert.Equal("one\n", await connection.RunAsync("echo one"));
        // Asked as a question of the jump host.
        Assert.Equal(
            [$"jump {first}", "program ProxyCommand from line 7"],
            questions.Asked.Take(2)
        );
        Assert.Contains(jump.Lines, line => line.Contains("Accepted", StringComparison.Ordinal));
    }

    /// <summary>Checked at the end of the close, so nothing waits for the program.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_close_of_the_session_leaves_no_program(bool isJump)
    {
        OpenSshHost.SkipWhereMissing();
        await using var first = await OpenSshHost.StartAsync(Folder.File("first"));
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        await using var workers = new TestWorkers(new TestLog());
        var os = new CountingTraits();
        var target = isJump
            ? host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                Route = new SshJump(Through(first, Folder.File("first_hosts"))),
            }
            : Through(host, KnownHosts);
        var connection = await new SshConnector(new TestLog(), workers.Workers)
        {
            Os = os,
        }.ConnectAsync(target, User(), CancellationToken.None);
        await using (connection)
        {
            Assert.Equal("one\n", await connection.RunAsync("echo one"));
            Assert.False(Assert.Single(os.Programs).Ended.IsCompleted);
        }

        os.CheckGone();
    }

    [Fact]
    public async Task A_refused_login_has_the_programs_errors()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var target = Through(host, KnownHosts, TestProgram.Hidden("mock-hint")) with
        {
            Credentials = [],
        };

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            Connector.ConnectAsync(target, User(), CancellationToken.None)
        );

        Assert.Equal(
            (SshFailure.LoginRefused, "mock-hint"),
            (failure.Failure, failure.ProgramErrors)
        );
    }

    /// <summary>The end of the server ends the program, and that ends the session with its exit code.</summary>
    [Fact]
    public async Task The_end_of_the_program_ends_the_session_with_its_reason()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        await using var connection = await Connector.ConnectAsync(
            Through(host, KnownHosts, TestProgram.Hidden("mock-hint")),
            User(),
            CancellationToken.None
        );
        await using var command = await connection.StartCommandAsync("cat", CancellationToken.None);

        host.Kill();
        var failure = await Assert.ThrowsAsync<SshException>(() =>
            command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
        );

        Assert.Equal(
            (SshFailure.ProgramEnded, new ProgramExit(0), "mock-hint"),
            (failure.Failure, failure.ProgramExit, failure.ProgramErrors)
        );
    }
}
