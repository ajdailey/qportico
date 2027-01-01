using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class BoundedLogTests
{
    /// <summary>The first writer is held inside the log until the second has written or waits for it.</summary>
    [Fact]
    public async Task The_line_that_says_no_more_come_is_the_last()
    {
        var log = new SlowLog();
        var bounded = new BoundedLog(log, new ManualTime(), 2, TimeSpan.FromMinutes(5));
        var second = new Thread(() => bounded.Warning("second"));
        log.Hold = () =>
        {
            second.Start();
            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                        log.Lines.Count > 0
                        || (second.ThreadState & ThreadState.WaitSleepJoin) != 0
                        || second.ThreadState == ThreadState.Stopped,
                    TestSettings.Bound
                )
            );
        };

        await Task.Run(() => bounded.Information("first"), CancellationToken.None).Bounded();
        Assert.True(second.Join(TestSettings.Bound));
        bounded.Information("third");

        Assert.Equal(["first", "second. Further ones are not logged for up to 5 min"], log.Lines);
    }

    /// <summary>What was used up on purpose must not hide what comes later.</summary>
    [Fact]
    public void Lines_come_again_after_the_span()
    {
        var time = new ManualTime();
        var log = new TestLog();
        var span = TimeSpan.FromMinutes(5);
        var bounded = new BoundedLog(log, time, 2, span);
        for (var round = 0; round < 3; round++)
        {
            bounded.Information("first");
            time.Advance(span - TimeSpan.FromTicks(1));
            bounded.Information("second");
            bounded.Information("dropped");
            // From the first line on, not from the last.
            time.Advance(TimeSpan.FromTicks(1));
        }

        Assert.Equal(6, log.Lines.Count);
        Assert.Equal(3, log.Lines.Count(line => line == "first"));
    }

    /// <summary>One line in a span has no word about others: the caller repeats it.</summary>
    [Fact]
    public void One_line_in_a_span_makes_a_pause()
    {
        var time = new ManualTime();
        var log = new TestLog();
        var pause = TimeSpan.FromMinutes(1);
        var bounded = new BoundedLog(log, time, 1, pause);

        Assert.True(bounded.TryWarning("full"));
        time.Advance(pause - TimeSpan.FromTicks(1));
        Assert.False(bounded.TryWarning("dropped"));
        time.Advance(TimeSpan.FromTicks(1));
        Assert.True(bounded.TryWarning("full"));

        Assert.Equal(["full", "full"], log.Warnings);
    }

    private sealed class SlowLog : IClientLog
    {
        private readonly Lock _lock = new();
        private readonly List<string> _lines = [];

        /// <summary>Runs once, before the next line is written.</summary>
        internal Action? Hold { get; set; }

        internal IReadOnlyList<string> Lines
        {
            get
            {
                lock (_lock)
                {
                    return [.. _lines];
                }
            }
        }

        public void Information(string text) => Add(text);

        public void Warning(string text) => Add(text);

        public void Debug(string text) => Add(text);

        private void Add(string text)
        {
            var hold = Hold;
            Hold = null;
            hold?.Invoke();
            lock (_lock)
            {
                _lines.Add(text);
            }
        }
    }
}
