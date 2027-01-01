using Avalonia.Headless.XUnit;

namespace QPortico.Ui.Tests;

public sealed class UiTasksTests
{
    [AvaloniaFact]
    public void A_failure_is_logged_without_its_message()
    {
        using var fixture = new WindowFixture();
        var tasks = new UiTasks(fixture.Activity, fixture.Logs.CreateLogger("Mock"));

        tasks.Start(
            "copy",
            () => throw new IOException("flagword"),
            () => throw new FormatException("flagword")
        );

        Assert.Contains("System.IO.IOException", fixture.Log[^2], StringComparison.Ordinal);
        Assert.Contains("System.FormatException", fixture.Log[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", string.Concat(fixture.Log), StringComparison.Ordinal);
    }
}
