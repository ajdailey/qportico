using Avalonia.Headless.XUnit;

namespace QPortico.Launcher.Tests.Acceptance;

public sealed class RealWindowTests
{
    [AvaloniaFact]
    public async Task A_start_that_fails_leaves_nothing_behind()
    {
        RealWindow? failed = null;
        var closed = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RealWindow.StartAsync(real =>
            {
                failed = real;
                real.Window.Closed += (_, _) => closed = true;
                throw new InvalidOperationException("mock failure");
            })
        );

        Assert.True(closed);
        Assert.False(failed!.Workers.TryStart("late", _ => Task.CompletedTask));
        Assert.False(Directory.Exists(Path.GetDirectoryName(failed.Settings)));
    }
}
