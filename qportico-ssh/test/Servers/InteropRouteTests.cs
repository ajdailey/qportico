using System.Globalization;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;
using QPortico.Ssh.Tests.OpenSsh;

namespace QPortico.Ssh.Tests.Servers;

/// <summary>Two servers of <c>scripts/ssh-interop.sh</c>, one behind the other. Without that script the tests skip.</summary>
public sealed class InteropRouteTests : IAsyncDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestWorkers _workers = new(new TestLog());

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
    }

    /// <summary>The transfer goes over both servers, which ask for new keys meanwhile.</summary>
    [Theory]
    [InlineData("openssh-7.4", "dropbear-current", false)]
    [InlineData("dropbear-current", "openssh-6.6-rsa", false)]
    [InlineData("mina", "openssh-current", false)]
    [InlineData("device", "openssh-6.6", false)]
    [InlineData("device-weak", "openssh-7.4", false)]
    [InlineData("dropbear-2019", "openssh-current", true)]
    [InlineData("openssh-current", "device", true)]
    public async Task One_server_leads_to_another(string first, string last, bool byProgram)
    {
        var jump = InteropServer
            .Get(first)
            .Target(_folder.File("first"), InteropServer.Key("ecdsa"));
        var server = InteropServer.Get(last);
        if (byProgram)
        {
            jump = jump with
            {
                Route = ProgramRunTests.Program(
                    _folder,
                    ["relay", jump.Port.ToString(CultureInfo.InvariantCulture)]
                ),
            };
        }
        var questions = InteropServer.Asked();
        var target = server.Target(_folder.File("last"), new SshPasswordCredential());

        await using var connection = await new SshConnector(
            new TestLog(),
            _workers.Workers
        ).ConnectAsync(
            target with
            {
                Route = new SshJump(jump),
            },
            questions,
            CancellationToken.None
        );
        if (InteropServer.Get(first).HasShortReplyQueue)
        {
            Assert.Equal("text\n", await connection.RunAsync("echo text"));
        }
        else
        {
            await using var command = await connection.StartCommandAsync(
                "cat",
                CancellationToken.None
            );
            await LongTransfer.RunAsync(command);
        }

        Assert.Equal(server.KeyExchange, connection.Protection.KeyExchange);
        Assert.Equal(byProgram ? 1 : 0, questions.Programs.Count);
    }
}
