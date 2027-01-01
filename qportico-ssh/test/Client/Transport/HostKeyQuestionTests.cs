using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>The time in which the user decides on the host's key, in the middle of the exchange.</summary>
public sealed class HostKeyQuestionTests
{
    [Fact]
    public async Task Nothing_is_sent_after_a_refused_key()
    {
        using var host = new ScriptedHost();
        await using var attempt = new Attempt(host.Near)
        {
            Decide = (_, _) => throw new SshException(SshFailure.HostNotTrusted, "mock"),
        };
        var playing = PlayAsync();

        var failure = await Assert.ThrowsAsync<SshException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        Assert.Equal(SshFailure.HostNotTrusted, failure.Failure);
        await attempt.DisposeAsync();
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
            await host.ExpectEndAsync();
        }
    }

    /// <summary>
    /// The host's <c>NEWKEYS</c> and more arrive while the user thinks. None of it is lost, and ours
    /// goes out only after the answer.
    /// </summary>
    [Fact]
    public async Task What_arrives_during_the_question_is_kept()
    {
        using var host = new ScriptedHost();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var attempt = new Attempt(host.Near)
        {
            Decide = (_, _) =>
            {
                asked.SetResult();
                return answer.Task;
            },
        };
        var exchanging = attempt.ExchangeAsync();
        await host.StartAsync();
        await host.ReplyAsync();
        await asked.Task.Bounded();
        var switching = host.NewKeysAsync();
        Assert.False(switching.IsCompleted);
        Assert.False(exchanging.IsCompleted);

        answer.SetResult();

        await switching.Bounded();
        await exchanging.Bounded();
        var accepting = host.AcceptAsync();
        await attempt.RequestServiceAsync().Bounded();
        await accepting.Bounded();
    }

    [Fact]
    public async Task A_host_that_hangs_up_ends_the_question()
    {
        using var host = new ScriptedHost();
        var ended = false;
        await using var attempt = new Attempt(host.Near)
        {
            Decide = async (key, cancel) =>
            {
                host.HangUp();
                await using var registration = cancel.Register(() => ended = true);
                await Task.Delay(Timeout.Infinite, cancel);
            },
        };
        var playing = PlayAsync();

        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        Assert.True(ended);
        await playing;

        async Task PlayAsync()
        {
            await host.StartAsync();
            await host.ReplyAsync();
        }
    }

    [Fact]
    public async Task A_cancel_ends_the_question_and_the_exchange()
    {
        using var host = new ScriptedHost();
        using var cancel = new CancellationTokenSource();
        await using var attempt = new Attempt(host.Near)
        {
            Cancel = cancel.Token,
            Decide = async (_, token) =>
            {
                await cancel.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
            },
        };
        var playing = ScriptedHost.EndedAsync(host.PlayAsync());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            attempt.ExchangeAsync().Beside(playing)
        );

        await attempt.DisposeAsync();
        await playing;
    }
}
