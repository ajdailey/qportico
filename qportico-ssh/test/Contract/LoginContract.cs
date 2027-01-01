using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

public abstract class LoginContract(Subject subject) : SshContract(subject)
{
    [Fact]
    public async Task A_wrong_password_is_asked_again()
    {
        await using var host = CreateHost();
        var questions = new Questions { Passwords = ["wrong", "right"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshPasswordCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["password 1", "password 2"], questions.Asked);
        Assert.Equal(["wrong", "right"], host.Passwords);
        CheckCleared(questions, 2);
    }

    [Fact]
    public async Task A_password_is_asked_three_times_at_most()
    {
        await using var host = CreateHost();
        var questions = new Questions { Passwords = ["a", "b", "c", "right"] };

        await FailAsync(
            Target(host, new SshPasswordCredential()),
            questions,
            SshFailure.LoginRefused
        );

        Assert.Equal(["a", "b", "c"], host.Passwords);
    }

    [Fact]
    public async Task A_password_the_user_does_not_give_moves_on()
    {
        await using var host = CreateHost(
            new HostBehavior { Question = new HostQuestion("Code", "", "Code: ", true, "42") }
        );
        var questions = new Questions { Answer = _ => ["42"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshPasswordCredential(), new SshInteractiveCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["password 1", "answer Code"], questions.Asked);
        Assert.Empty(host.Passwords);
    }

    [Fact]
    public async Task Without_a_credential_the_login_is_refused()
    {
        await using var host = CreateHost();
        var questions = new Questions();

        await FailAsync(Target(host), questions, SshFailure.LoginRefused);

        Assert.Empty(questions.Asked);
    }

    /// <summary>The test process names an agent that does not exist.</summary>
    [Fact]
    public async Task A_missing_agent_moves_on()
    {
        await using var host = CreateHost();

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshAgentCredential(), new SshPasswordCredential()),
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

        Assert.Equal(["right"], host.Passwords);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_hosts_questions_reach_the_user(bool secret)
    {
        var question = new HostQuestion("Code", "Look at the token.", "Code: ", secret, "42");
        await using var host = CreateHost(new HostBehavior { Question = question });
        var requests = new List<SshInteractiveRequest>();
        var questions = new Questions
        {
            Answer = request =>
            {
                requests.Add(request);
                return [requests.Count == 1 ? "41" : "42"];
            },
        };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshInteractiveCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["41", "42"], host.Answers);
        CheckCleared(questions, 2);
        Assert.All(requests, request =>
        {
            Assert.Equal(("Code", "Look at the token."), (request.Title, request.Instruction));
            Assert.Equal([new SshInteractiveQuestion("Code: ", secret)], request.Questions);
        });
    }

    [Fact]
    public async Task Each_banner_is_shown_once()
    {
        await using var host = CreateHost(
            new HostBehavior { Password = "right", Banners = ["Mock notice\n", "Second"] }
        );
        var questions = new Questions { Passwords = ["wrong", "right"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshPasswordCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal(["Mock notice\n", "Second"], questions.Banners);
    }

    /// <summary>The bound falls between the two halves of the last character.</summary>
    [Fact]
    public async Task A_long_banner_is_cut()
    {
        var full = new string('x', 16_384);
        var split = new string('x', 16_383);
        await using var host = CreateHost(
            new HostBehavior
            {
                Password = "right",
                Banners = [full, full + "y", split + "\U0001F600"],
            }
        );
        var questions = new Questions { Passwords = ["right"] };

        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshPasswordCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Equal([full, full, split], questions.Banners);
    }

    [Fact]
    public async Task A_host_that_does_not_listen_is_unreachable()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var e = await FailAsync(
            new SshTarget("127.0.0.1", "someone", port) { KnownHosts = [KnownHosts] },
            new Questions(),
            SshFailure.Unreachable
        );

        Assert.IsType<SocketException>(e.InnerException);
    }

    [Theory]
    [InlineData("a b", 22)]
    [InlineData("", 22)]
    [InlineData("127.0.0.1", 0)]
    public async Task An_impossible_address_is_unreachable(string name, int port) =>
        await FailAsync(
            new SshTarget(name, "someone", port) { KnownHosts = [KnownHosts] },
            new Questions(),
            SshFailure.Unreachable
        );

    [Fact]
    public async Task A_host_that_says_nothing_times_out()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();

        var e = await FailAsync(
            new SshTarget("127.0.0.1", "someone", ((IPEndPoint)silent.LocalEndpoint).Port)
            {
                KnownHosts = [KnownHosts],
                Timeout = TimeSpan.FromMilliseconds(200),
            },
            new Questions(),
            SshFailure.TimedOut
        );

        Assert.Equal(TimeSpan.FromMilliseconds(200), e.Limit);
    }

    [Fact]
    public async Task A_host_that_hangs_up_loses_the_connection()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
#pragma warning disable CA2025 // Awaited below; a listener closed early only ends it.
        var hangUp = HangUpAsync(listener);
#pragma warning restore CA2025

        await FailAsync(
            new SshTarget("127.0.0.1", "someone", ((IPEndPoint)listener.LocalEndpoint).Port)
            {
                KnownHosts = [KnownHosts],
                Timeout = TestSettings.Bound,
            },
            new Questions(),
            SshFailure.ConnectionLost
        );
        await hangUp;
    }

    /// <summary>The question ignores its token, as a careless view would.</summary>
    [Fact]
    public async Task Canceling_ends_an_open_question()
    {
        await using var host = CreateHost();
        var target = Target(host, new SshPasswordCredential());
        File.Delete(KnownHosts);
        using var cancel = new CancellationTokenSource();
        var never = new TaskCompletionSource<SshTrust>();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                asked.SetResult();
                return new ValueTask<SshTrust>(never.Task);
            },
        };

        var connecting = Connector.ConnectAsync(target, questions, cancel.Token);
        await asked.Task.Bounded();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting.Bounded());
        Assert.False(File.Exists(KnownHosts));
    }

    private static async Task HangUpAsync(TcpListener listener)
    {
        using var client = await listener.AcceptTcpClientAsync();
    }
}
