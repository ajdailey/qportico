using Avalonia.Headless.XUnit;

namespace QPortico.Ui.Tests;

public sealed class UiTasksTests
{
    [AvaloniaFact]
    public void A_failure_shows_no_name_with_a_colon()
    {
        using var fixture = new WindowFixture();
        fixture.Names.Add("me:flagword");
        var tasks = new UiTasks(fixture.Activity, fixture.Logs.CreateLogger("Mock"));

        tasks.Start(
            "copy",
            () => throw new IOException("one me:flagword"),
            () => throw new IOException("two me:flagword")
        );

        Assert.Contains("one ...", fixture.Log[^2], StringComparison.Ordinal);
        Assert.Contains("two ...", fixture.Log[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", string.Concat(fixture.Log), StringComparison.Ordinal);
    }
}
