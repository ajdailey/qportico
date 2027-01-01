using QPortico.Core.Ssh;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>A host that hangs up behind its key: the first verdict still counts, and nobody is asked.</summary>
public sealed class HostKeyHangUpTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly CancellationTokenSource _connection = new();
    private readonly CancellationTokenSource _login = new();
    private readonly Questions _questions = new();
    private readonly ManualTime _time = new();

    private string KnownHosts => _folder.File("known_hosts");

    public void Dispose()
    {
        _connection.Dispose();
        _login.Dispose();
        _folder.Dispose();
    }

    [Theory]
    [InlineData("river {OTHER}", SshFailure.HostKeyChanged)]
    [InlineData("@revoked * {KEY}", SshFailure.HostKeyRevoked)]
    [InlineData("@revoke * {KEY}", SshFailure.KnownHostsUnreadable)]
    public async Task A_refusal_stands(string line, SshFailure expected)
    {
        var deciding = DecideAsync(line, _connection.Cancel);

        var e = await Assert.ThrowsAsync<SshException>(() => deciding.Bounded());
        Assert.Equal(expected, e.Failure);
        Assert.Empty(_questions.Asked);
    }

    [Theory]
    [InlineData("lake {KEY}")]
    [InlineData("river ssh-ed25519 AAAA")]
    public async Task A_question_is_not_asked(string line)
    {
        var deciding = DecideAsync(line, _connection.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deciding.Bounded());
        Assert.Empty(_questions.Asked);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public async Task The_verdict_has_a_limit(int milliseconds, bool isOver)
    {
        var deciding = DecideAsync("river {OTHER}", () =>
        {
            _connection.Cancel();
            _time.Advance(HostKeyDecision.Patience + TimeSpan.FromMilliseconds(milliseconds));
        });

        var e = await Assert.ThrowsAnyAsync<Exception>(() => deciding.Bounded());
        Assert.Equal(isOver, e is OperationCanceledException);
    }

    /// <summary>A slow file is no reason to fail while the connection stands.</summary>
    [Fact]
    public async Task The_limit_starts_with_the_end_of_the_connection()
    {
        await DecideAsync("river {KEY}", () => _time.Advance(HostKeyDecision.Patience * 2))
            .Bounded();
    }

    [Fact]
    public async Task The_end_of_the_login_ends_the_verdict_at_once()
    {
        var deciding = DecideAsync("river {OTHER}", _login.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deciding.Bounded());
    }

    /// <summary>The same over a connection.</summary>
    [Theory]
    [InlineData("mock.example {OTHER}", SshFailure.HostKeyChanged)]
    [InlineData("@revoked * {KEY}", SshFailure.HostKeyRevoked)]
    public async Task The_user_learns_it(string line, SshFailure expected)
    {
        await using var scene = new LoginScene
        {
            Questions = _questions,
            KnownHosts = [KnownHosts],
        };
        var own = QPortico.Ssh.Client.Crypto.PublicKey.Parse(scene.Host.OwnKey);
        Write(line, own.Line);
        scene.Begin();
        await scene.Host.StartAsync();
        await scene.Host.ReplyAsync();

        scene.Host.HangUp();

        var e = await scene.FailAsync(expected);
        Assert.Equal(own.Fingerprint, e.HostKey!.Fingerprint);
    }

    private Task DecideAsync(string line, Action reading)
    {
        Write(line, MockKeys.P256.Line);
        var target = new SshTarget("river", "me") { KnownHosts = [KnownHosts] };
        var decision = new HostKeyDecision(
            target,
            _questions,
            new TestLog(),
            new WatchedFiles { Reading = reading },
            _time
        )
        {
            Login = _login.Token,
        };
        return decision.DecideAsync(new(MockKeys.P256), _connection.Token);
    }

    private void Write(string line, string key) =>
        File.WriteAllText(
            KnownHosts,
            line.Replace("{KEY}", key, StringComparison.Ordinal)
                .Replace("{OTHER}", MockKeys.OtherP256.Line, StringComparison.Ordinal) + "\n"
        );
}
