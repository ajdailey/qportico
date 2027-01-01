using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

public sealed class LoginTimerTests
{
    private static readonly TimeSpan _second = TimeSpan.FromSeconds(1);

    private readonly ManualTime _time = new();

    [Fact]
    public async Task The_time_of_an_answer_does_not_count()
    {
        using var timer = new LoginTimer(10 * _second, _time, CancellationToken.None);
        _time.Advance(6 * _second);

        for (var i = 0; i < 2; i++)
        {
            var answer = await timer.PauseAsync(_ =>
            {
                _time.Advance(100 * _second);
                return ValueTask.FromResult("answer");
            });
            Assert.Equal("answer", answer);
        }

        _time.Advance(3 * _second);
        Assert.False(timer.Expired);
        _time.Advance(1 * _second);
        Assert.True(timer.Expired);
        Assert.True(timer.Token.IsCancellationRequested);
    }

    [Fact]
    public void The_time_of_our_own_work_does_not_count()
    {
        using var timer = new LoginTimer(10 * _second, _time, CancellationToken.None);
        _time.Advance(6 * _second);

        timer.Pause(() =>
        {
            _time.Advance(100 * _second);
            return true;
        });

        _time.Advance(3 * _second);
        Assert.False(timer.Expired);
        _time.Advance(1 * _second);
        Assert.True(timer.Expired);
    }

    [Fact]
    public async Task Canceling_ends_a_question_that_ignores_it_and_is_no_timeout()
    {
        using var cancel = new CancellationTokenSource();
        using var timer = new LoginTimer(10 * _second, _time, cancel.Token);
        var never = new TaskCompletionSource<bool>();

        var asking = timer.PauseAsync(_ => new ValueTask<bool>(never.Task)).AsTask();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.Bounded());
        Assert.False(timer.Expired);
    }

    [Fact]
    public async Task No_question_is_asked_once_the_time_is_up()
    {
        using var timer = new LoginTimer(_second, _time, CancellationToken.None);
        _time.Advance(_second);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await timer.PauseAsync<bool>(_ => throw new InvalidOperationException("asked"))
        );
    }
}
