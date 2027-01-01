using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>The user is asked for each signature, and a host cannot wear the user down.</summary>
public sealed class AgentPermissionTests : IDisposable
{
    private static readonly SshAgentUse _use = new(
        new("mock", "SHA256:mock"),
        "",
        new SshUnknownSigning()
    );

    private readonly ManualTime _time = new();
    private readonly TestLog _log = new();
    private readonly Questions _questions = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly AgentPermission _permission;

    public AgentPermissionTests() => _permission = new(_questions, _time, _log);

    public void Dispose()
    {
        _permission.Dispose();
        _cancel.Dispose();
    }

    [Fact]
    public async Task One_yes_is_good_for_one_signature()
    {
        var answers = new Queue<bool>([true, false]);
        _questions.Allow = (_, _) => Task.FromResult(answers.Dequeue());

        Assert.True(await AskAsync());
        Assert.False(await AskAsync());
        Assert.Equal(2, _questions.AgentUses.Count);
    }

    [Fact]
    public async Task After_two_minutes_without_an_answer_it_is_refused()
    {
        var open = Hold();
        var asking = AskAsync();
        await _time.DueIn(AgentPermission.AnswerLimit).Bounded();

        _time.Advance(AgentPermission.AnswerLimit - TimeSpan.FromTicks(1));
        Assert.False(asking.IsCompleted);
        _time.Advance(TimeSpan.FromTicks(1));

        Assert.False(await asking);
        // It comes too late.
        open.SetResult(true);
        _time.Advance(AgentPermission.Gap);
        _questions.Allow = (_, _) => Task.FromResult(true);
        Assert.True(await AskAsync());
    }

    [Fact]
    public async Task After_refusals_in_a_row_nobody_is_asked_for_a_while()
    {
        await RefuseAsync(AgentPermission.MostRefusals);
        _questions.Allow = (_, _) => Task.FromResult(true);

        Assert.False(await AskAsync());
        _time.Advance(AgentPermission.Rest - TimeSpan.FromTicks(1));
        Assert.False(await AskAsync());
        Assert.Equal(AgentPermission.MostRefusals, _questions.AgentUses.Count);
        Assert.Single(_log.Warnings);

        _time.Advance(TimeSpan.FromTicks(1));
        Assert.True(await AskAsync());
    }

    [Fact]
    public async Task After_a_rest_one_more_refusal_starts_the_next()
    {
        await RefuseAsync(AgentPermission.MostRefusals);
        _time.Advance(AgentPermission.Rest);

        await RefuseAsync(1);
        await AskAsync();

        Assert.Equal(AgentPermission.MostRefusals + 1, _questions.AgentUses.Count);
    }

    /// <summary>The user is told once for each pause, and a host cannot ask for another one inside it.</summary>
    [Fact]
    public async Task A_pause_is_told_once_and_ends_by_time()
    {
        await RefuseAsync(AgentPermission.MostRefusals - 1);
        Assert.Empty(_questions.Pauses);
        await RefuseAsync(1);
        for (var i = 0; i < 100; i++)
        {
            Assert.False(await AskAsync());
        }

        var pause = Assert.Single(_questions.Pauses);
        Assert.Equal(AgentPermission.Rest, pause.Length);
        _time.Advance(AgentPermission.Rest - TimeSpan.FromTicks(1));
        Assert.False(pause.Ended.IsCancellationRequested);
        _time.Advance(TimeSpan.FromTicks(1));
        Assert.True(pause.Ended.IsCancellationRequested);
        await RefuseAsync(1);
        Assert.Equal(2, _questions.Pauses.Count);
    }

    [Fact]
    public async Task The_user_ends_a_pause_and_refuses_as_often_as_at_first()
    {
        await RefuseAsync(AgentPermission.MostRefusals);
        var first = Assert.Single(_questions.Pauses);

        first.Resume();

        Assert.True(first.Ended.IsCancellationRequested);
        await RefuseAsync(AgentPermission.MostRefusals - 1);
        Assert.Single(_questions.Pauses);
        await RefuseAsync(1);
        var second = _questions.Pauses.Last();
        Assert.NotSame(first, second);
        // A late press of the button of the first one.
        first.Resume();
        Assert.False(second.Ended.IsCancellationRequested);
        Assert.False(await AskAsync());
        Assert.Equal(2 * AgentPermission.MostRefusals, _questions.AgentUses.Count);
    }

    [Fact]
    public async Task A_pause_ends_with_the_connection()
    {
        await RefuseAsync(AgentPermission.MostRefusals);
        var pause = Assert.Single(_questions.Pauses);

        _permission.Dispose();

        Assert.True(pause.Ended.IsCancellationRequested);
        pause.Resume();
    }

    [Fact]
    public async Task A_yes_ends_the_row()
    {
        await RefuseAsync(AgentPermission.MostRefusals - 1);
        _questions.Allow = (_, _) => Task.FromResult(true);
        Assert.True(await AskAsync());
        await RefuseAsync(AgentPermission.MostRefusals - 1);
        _questions.Allow = (_, _) => Task.FromResult(true);

        Assert.True(await AskAsync());
    }

    /// <summary>Otherwise a host could make questions flash up without an end.</summary>
    [Fact]
    public async Task A_question_the_host_takes_back_counts_as_refused()
    {
        for (var i = 0; i < AgentPermission.MostRefusals; i++)
        {
            _time.Advance(AgentPermission.Gap);
            using var gone = new CancellationTokenSource();
            Hold();
            var asking = _permission.AskAsync(_use, gone.Token);
            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.Bounded());
        }
        _questions.Allow = (_, _) => Task.FromResult(true);

        Assert.False(await AskAsync());
        Assert.Equal(AgentPermission.MostRefusals, _questions.AgentUses.Count);
    }

    /// <summary>The user has read the one, and the next in its place would look nearly the same.</summary>
    [Fact]
    public async Task After_a_question_the_user_has_not_answered_none_shows_for_a_moment()
    {
        using var gone = new CancellationTokenSource();
        Hold();
        var withdrawn = _permission.AskAsync(_use, gone.Token);
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawn.Bounded());
        _questions.Allow = (_, _) => Task.FromResult(true);

        var asking = AskAsync();
        await _time.DueIn(AgentPermission.Gap).Bounded();
        _time.Advance(AgentPermission.Gap - TimeSpan.FromTicks(1));
        Assert.Single(_questions.AgentUses);
        Assert.False(asking.IsCompleted);
        _time.Advance(TimeSpan.FromTicks(1));

        Assert.True(await asking);
        // The user has answered this one, so the next one shows at once.
        Assert.True(await AskAsync());
    }

    /// <summary>The pause before it can pass while the user looks elsewhere.</summary>
    [Fact]
    public async Task Until_the_user_answers_each_question_says_that_it_is_a_new_one()
    {
        _questions.Allow = (_, _) => Task.FromResult(false);
        await AskAsync();
        // One that is taken back, then one without an answer in time.
        using var gone = new CancellationTokenSource();
        Hold();
        var withdrawn = _permission.AskAsync(_use, gone.Token);
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawn.Bounded());
        _time.Advance(AgentPermission.Gap);
        var late = AskAsync();
        await _time.DueIn(AgentPermission.AnswerLimit).Bounded();
        _time.Advance(AgentPermission.AnswerLimit);
        Assert.False(await late);
        // These were 3 without a yes. The pause does not take the note away.
        _time.Advance(AgentPermission.Rest);
        _questions.Allow = (_, _) => Task.FromResult(true);

        Assert.True(await AskAsync());
        Assert.True(await AskAsync());

        Assert.Equal(
            [false, false, true, true, false],
            _questions.AgentUses.Select(use => use.IsAfterUnanswered)
        );
    }

    [Fact]
    public async Task One_question_shows_at_a_time_and_few_wait()
    {
        var open = Hold();
        var first = AskAsync();
        var waiting = Enumerable
            .Range(0, AgentPermission.MostWaiting)
            .Select(_ => _permission.AskAsync(_use, _cancel.Token))
            .ToArray();

        // One more than may wait: it has its answer at once, although the first question is open.
        Assert.False(await AskAsync());

        Assert.Single(_questions.AgentUses);
        Assert.DoesNotContain(waiting, each => each.IsCompleted);
        _questions.Allow = (_, _) => Task.FromResult(true);
        open.SetResult(true);
        Assert.True(await first);
        Assert.All(await Task.WhenAll(waiting).Bounded(), Assert.True);
        // The places are free again.
        Assert.True(await AskAsync());
    }

    [Fact]
    public async Task One_that_waits_can_give_up()
    {
        var open = Hold();
        var first = AskAsync();
        var waiting = _permission.AskAsync(_use, _cancel.Token);

        await _cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.Bounded());
        open.SetResult(true);
        Assert.True(await first);
        Assert.Single(_questions.AgentUses);
    }

    private Task<bool> AskAsync() => _permission.AskAsync(_use, CancellationToken.None).Bounded();

    private async Task RefuseAsync(int times)
    {
        _questions.Allow = (_, _) => Task.FromResult(false);
        for (var i = 0; i < times; i++)
        {
            Assert.False(await AskAsync());
        }
    }

    /// <summary>The next question stays open.</summary>
    private TaskCompletionSource<bool> Hold()
    {
        var open = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        _questions.Allow = (_, _) => open.Task;
        return open;
    }
}
