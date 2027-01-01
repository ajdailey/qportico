using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Fixture;
using QPortico.Ssh.Tests.OpenSsh;

namespace QPortico.Ssh.Tests.Servers;

/// <summary>Our client on the servers of <c>scripts/ssh-interop.sh</c>. Without that script the tests skip.</summary>
public sealed class InteropTests : IAsyncDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestWorkers _workers = new(new TestLog());

    public static TheoryData<string> Servers => Names(_ => true);

    public static TheoryData<string> WeakServers => Names(server => server.IsWeak);

    public static TheoryData<string> StrongServers => Names(server => !server.IsWeak);

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task A_password_logs_in_and_the_protection_is_known(string name)
    {
        var server = InteropServer.Get(name);
        var questions = InteropServer.Asked();

        await using var connection = await ConnectAsync(
            server,
            questions,
            new SshPasswordCredential()
        );

        var protection = connection.Protection;
        Assert.Equal(
            (server.KeyExchange, server.HostKey, server.Cipher),
            (protection.KeyExchange, protection.HostKey.Type, protection.Cipher)
        );
        Assert.Equal(server.Weak, protection.Weak);
        Assert.Equal("password 1", questions.Asked.Last());
        Assert.Equal("text\n", await connection.RunAsync("echo text"));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task Questions_log_in(string name)
    {
        var server = InteropServer.Get(name);
        var questions = InteropServer.Asked();

        var login = ConnectAsync(server, questions, new SshInteractiveCredential());

        if (!server.HasQuestions)
        {
            var e = await Assert.ThrowsAsync<SshException>(() => login);
            Assert.Equal(SshFailure.LoginRefused, e.Failure);
            return;
        }
        await using var connection = await login;
        Assert.StartsWith("answer", questions.Asked.Last(), StringComparison.Ordinal);
        Assert.Equal("text\n", await connection.RunAsync("echo text"));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task Each_type_of_key_logs_in(string name)
    {
        var server = InteropServer.Get(name);
        await LogInAsync("ecdsa", accepted: true);
        await LogInAsync("ed25519", server.HasEd25519Login);
        await LogInAsync("rsa", server.HasRsaWithSha2 || server.IsWeak);

        async Task LogInAsync(string type, bool accepted)
        {
            var login = ConnectAsync(server, InteropServer.Asked(), InteropServer.Key(type));
            if (accepted)
            {
                await using var connection = await login;
                Assert.Equal("text\n", await connection.RunAsync("echo text"));
                return;
            }
            var e = await Assert.ThrowsAsync<SshException>(() => login);
            Assert.Equal(SshFailure.LoginRefused, e.Failure);
            Assert.Equal(type == "rsa" ? SshAlgorithmKind.LoginSignature : null, e.Mismatch?.Kind);
        }
    }

    [Theory]
    [MemberData(nameof(WeakServers))]
    public async Task A_weak_server_is_refused_unless_the_user_allows_it(string name)
    {
        var target = InteropServer
            .Get(name)
            .Target(_folder.File("known_hosts"), new SshPasswordCredential());
        var questions = InteropServer.Asked();

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Connector()
                .ConnectAsync(target with { AllowWeak = false }, questions, CancellationToken.None)
        );

        Assert.Equal(SshFailure.NoCommonAlgorithm, e.Failure);
        Assert.True(e.Mismatch!.WeakWouldHelp);
        Assert.Empty(questions.Asked);
    }

    [Theory]
    [MemberData(nameof(StrongServers))]
    public async Task Allowing_weak_algorithms_uses_none_where_better_ones_are(string name)
    {
        var server = InteropServer.Get(name);
        var target = server.Target(_folder.File("known_hosts"), new SshPasswordCredential());

        await using var connection = await Connector()
            .ConnectAsync(
                target with
                {
                    AllowWeak = true,
                },
                InteropServer.Asked(),
                CancellationToken.None
            );

        Assert.Empty(connection.Protection.Weak);
        Assert.Equal(server.KeyExchange, connection.Protection.KeyExchange);
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task A_shell_runs_and_reports_its_status(string name)
    {
        var server = InteropServer.Get(name);
        await using var connection = await ConnectAsync(server);
        await using var shell = await connection.OpenShellAsync(
            "xterm-256color",
            new TerminalSize(80, 24),
            CancellationToken.None
        );

        await shell.WriteAsync("echo \"[$((40 + 2))]\"\n");
        await shell.ReadUntilAsync("[42]");
        if (server.HasTerminal)
        {
            await shell.WriteAsync("echo \"[$TERM $(stty size)]\"\n");
            await shell.ReadUntilAsync("[xterm-256color 24 80]");
            shell.Resize(new TerminalSize(132, 43));
            await shell.WriteAsync("echo \"[$(stty size)]\"\n");
            await shell.ReadUntilAsync("[43 132]");
        }
        await shell.WriteAsync("exit 3\n");
        while (await shell.ReadAsync(new byte[1024], CancellationToken.None).AsTask().Bounded() > 0)
        {
            // What the shell prints as it ends.
        }
        Assert.Equal(
            new ProgramExit(3),
            await shell.WaitForExitAsync(CancellationToken.None).Bounded()
        );
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task A_second_program_runs_beside_the_first_where_the_server_allows_it(string name)
    {
        var server = InteropServer.Get(name);
        await using var connection = await ConnectAsync(server);
        await using var first = await connection.StartCommandAsync("cat", CancellationToken.None);

        if (server.HasOneChannel)
        {
            var e = await Assert.ThrowsAsync<SshException>(() => connection.RunAsync("echo two"));
            Assert.Equal(SshFailure.RequestRefused, e.Failure);
        }
        else
        {
            Assert.Equal("two\n", await connection.RunAsync("echo two"));
        }

        await first.WriteAsync("one"u8.ToArray(), CancellationToken.None);
        first.CloseInput();
        Assert.Equal("one"u8.ToArray(), (await first.ReadToEndAsync()).Output);
    }

    /// <summary>The servers ask for new keys after 5 MB, and we after 3 MB in the second case.</summary>
    [Theory]
    [MemberData(nameof(Servers))]
    public async Task New_keys_of_the_server_lose_nothing(string name) =>
        await TransferAsync(InteropServer.Get(name), null);

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task New_keys_of_ours_lose_nothing(string name) =>
        await TransferAsync(InteropServer.Get(name), () =>
            new RekeyPolicy(TimeProvider.System) { MostBytes = 3_000_000 }
        );

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task Each_tunnel_carries_both_directions(string name)
    {
        var server = InteropServer.Get(name);
        await using var echo = new EchoServer();
        foreach (var kind in new[] { "local", "remote", "proxy" })
        {
            await using var connection = await ConnectAsync(server);
            await using var tunnel = await TunnelClient.OpenAsync(connection, kind, echo.Address);

            using var client = await TunnelClient.DialAsync(tunnel, kind, echo.Address);

            if (kind == "remote" && !server.HasHalfClose)
            {
                var stream = client.GetStream();
                await stream.WriteAsync("text"u8.ToArray(), CancellationToken.None);
                var answer = new byte[4];
                await stream.ReadExactlyAsync(answer, CancellationToken.None).AsTask().Bounded();
                Assert.Equal("text"u8.ToArray(), answer);
                continue;
            }
            Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));
        }
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task A_server_that_hangs_up_ends_the_connection(string name)
    {
        await using var connection = await ConnectAsync(InteropServer.Get(name));

        var e = await Assert.ThrowsAsync<SshException>(HangUpAsync);

        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
        await connection.Closed.WaitAsync();

        // The end can come before or after the server's answer to the start.
        async Task HangUpAsync()
        {
            await using var command = await connection.StartCommandAsync(
                "exec /hangup",
                CancellationToken.None
            );
            await command.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded();
        }
    }

    private async Task TransferAsync(InteropServer server, Func<RekeyPolicy>? newKeys)
    {
        var renewed = 0;
        var log = new TestLog
        {
            Logged = line =>
                _ = line == "New keys are in use" ? Interlocked.Increment(ref renewed) : 0,
        };
        await using var connection = await Connector(log, newKeys)
            .ConnectAsync(
                Known(server, new SshPasswordCredential()),
                InteropServer.Asked(),
                CancellationToken.None
            );
        await using var command = await connection.StartCommandAsync(
            server.HasShortReplyQueue ? "cat > /dev/null" : "cat",
            CancellationToken.None
        );

        await (
            server.HasShortReplyQueue
                ? LongTransfer.SendAsync(command)
                : LongTransfer.RunAsync(command)
        );

        Assert.Equal(
            new ProgramExit(0),
            await command.WaitForExitAsync(CancellationToken.None).Bounded()
        );
        // 20 MB or more, so a limit of 5 MB is passed several times.
        var isRenewed = newKeys is not null || server.AsksForNewKeys;
        Assert.InRange(renewed, isRenewed ? 3 : 0, isRenewed ? int.MaxValue : 0);
    }

    private static TheoryData<string> Names(Func<InteropServer, bool> isWanted) =>
        [.. InteropServer.All.Where(isWanted).Select(server => server.Name)];

    private SshConnector Connector(TestLog? log = null, Func<RekeyPolicy>? newKeys = null) =>
        new(log ?? new TestLog(), _workers.Workers) { NewKeys = newKeys };

    private SshTarget Known(InteropServer server, params SshCredential[] credentials) =>
        server.Target(_folder.File("known_hosts"), credentials);

    private Task<ISshConnection> ConnectAsync(InteropServer server) =>
        ConnectAsync(server, InteropServer.Asked(), new SshPasswordCredential());

    private Task<ISshConnection> ConnectAsync(
        InteropServer server,
        Questions questions,
        params SshCredential[] credentials
    ) => Connector().ConnectAsync(Known(server, credentials), questions, CancellationToken.None);
}
