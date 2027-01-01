using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Whole connections over one and two jump hosts, each a server of its own.</summary>
public sealed class JumpHostsTests() : SshContract(Subject.Own)
{
    [Fact]
    public async Task Each_host_on_the_way_has_its_own_login_and_the_end_reaches_all()
    {
        await using var last = Host("three", []);
        await using var second = Host("two", new() { ["last.invalid"] = last.Port });
        await using var first = Host("one", new() { ["second.invalid"] = second.Port });
        var questions = new Questions
        {
            Passwords = ["three"],
            Jumps = new()
            {
                [first.Port] = new Questions { Passwords = ["one"] },
                [2] = new Questions { Passwords = ["two"] },
            },
        };
        // The way to the second host is a setting of that host.
        questions.Jumps[2].Jumps[first.Port] = questions.Jumps[first.Port];
        var target = Target("last.invalid", 3) with
        {
            Route = new SshJump(
                Target("second.invalid", 2) with
                {
                    Route = new SshJump(Target("127.0.0.1", first.Port)),
                }
            ),
        };

        await using (
            var connection = await Connector.ConnectAsync(target, questions, CancellationToken.None)
        )
        {
            Assert.Equal("mock", await connection.RunAsync("print mock"));
            Assert.Equal(last.Fingerprint, connection.Protection.HostKey.Fingerprint);
        }

        Assert.Equal(["one"], first.Passwords);
        Assert.Equal(["two"], second.Passwords);
        Assert.Equal(["three"], last.Passwords);
        Assert.Equal(["second.invalid:2"], first.Targets);
        Assert.Equal(["last.invalid:3"], second.Targets);
        await Wait.Until(() => !last.HasClients);
        await Wait.Until(() => !second.HasClients);
        await Wait.Until(() => !first.HasClients);
        var names = (await File.ReadAllLinesAsync(KnownHosts, CancellationToken.None)).Select(
            line => line.Split(' ')[0]
        );
        Assert.Equal(
            [$"[127.0.0.1]:{first.Port}", "[second.invalid]:2", "[last.invalid]:3"],
            names
        );
    }

    [Fact]
    public async Task The_failure_names_the_host_in_the_middle()
    {
        await using var second = Host("two", []);
        await using var first = Host("one", new() { ["second.invalid"] = second.Port });
        var target = Target("last.invalid", 3) with
        {
            Route = new SshJump(
                Target("second.invalid", 2) with
                {
                    Route = new SshJump(Target("127.0.0.1", first.Port)),
                }
            ),
        };
        var questions = new Questions
        {
            Jumps = new()
            {
                [2] = new Questions
                {
                    Passwords = ["wrong"],
                    Jumps = new() { [first.Port] = new Questions { Passwords = ["one"] } },
                },
            },
        };

        var e = await Assert.ThrowsAsync<SshException>(() =>
            Connector.ConnectAsync(target, questions, CancellationToken.None).Bounded()
        );

        Assert.Equal((SshFailure.LoginRefused, "second.invalid"), (e.Failure, e.JumpHost?.Host));
        await Wait.Until(() => !first.HasClients);
    }

    /// <summary>The bytes go through two windows, one in the other, in both directions.</summary>
    [Fact]
    public async Task Tunnels_work_behind_a_jump_host()
    {
        await using var echo = new EchoServer();
        await using var last = Host("two", []);
        await using var first = Host("one", new() { ["last.invalid"] = last.Port });
        var questions = new Questions
        {
            Passwords = ["two"],
            Jumps = new() { [first.Port] = new Questions { Passwords = ["one"] } },
        };
        await using var connection = await Connector.ConnectAsync(
            Target("last.invalid", 3) with
            {
                Route = new SshJump(Target("127.0.0.1", first.Port)),
            },
            questions,
            CancellationToken.None
        );
        await using var tunnel = await TunnelClient.OpenAsync(connection, "local", echo.Address);
        using var client = await TunnelClient.DialAsync(tunnel, "local", echo.Address);
        var stream = client.GetStream();
        var sent = Encoding.ASCII.GetBytes("through both");

        await stream.WriteAsync(sent, CancellationToken.None);
        var received = new byte[sent.Length];
        await stream.ReadExactlyAsync(received, CancellationToken.None).AsTask().Bounded();

        Assert.Equal(sent, received);
        // The jump host sees the way, and not the tunnel.
        Assert.Equal(["last.invalid:3"], first.Targets);
        Assert.Single(last.Targets);
    }

    private static ManagedHost Host(string password, Dictionary<string, int> names) =>
        new(new HostBehavior { Password = password, Names = names }, Subject.Own.Ciphers);

    private SshTarget Target(string host, int port) =>
        new(host, "someone", port)
        {
            KnownHosts = [KnownHosts],
            Credentials = [new SshPasswordCredential()],
            Timeout = TestSettings.Bound,
        };
}
