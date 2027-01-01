using Microsoft.Extensions.Logging;
using QPortico.App.Controller;

namespace QPortico.App.Tests.Controller;

/// <summary>The fixed-width fonts of the Preferences dialog, found on a worker.</summary>
public sealed class FontListTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeFontReader _reader = new();
    private readonly FontList _list;

    public FontListTests() =>
        _list = new FontList(
            _services.App.Workers,
            _services.Ui,
            _reader,
            _services.App.Logs.CreateLogger<FontList>()
        );

    public void Dispose() => _services.Dispose();

    [Fact]
    public void The_fixed_width_ones_come_in_the_order_of_their_names()
    {
        _reader.Installed = () => ["mock c", "Mock B", "Mock Serif", "Mock A", "MOCK A"];
        _reader.Measure = family => family != "Mock Serif";

        Assert.Equal(["Mock A", "Mock B", "mock c"], Find());
    }

    /// <summary>A name the settings cannot keep, or that the toolkit reads as something else.</summary>
    [Fact]
    public void A_name_that_cannot_be_saved_is_left_out_and_not_opened()
    {
        string[] strange =
        [
            "",
            " Mock",
            "Mock ",
            "Mock\nlog.file=true",
            "Mock\0",
            "file:///mock#Mono",
            "Mock, Mono",
            "$Default",
            ".Mock UI",
            new string('m', 129),
            "Mock \u202e Mono",
        ];
        _reader.Installed = () => [.. strange, "_Mock"];

        Assert.Equal(["_Mock"], Find());
        Assert.Single(_reader.Measured);
    }

    [Fact]
    public void A_damaged_font_is_left_out_and_logged_without_its_name()
    {
        _reader.Installed = () => ["Mock A", "flagword", "Mock B", "flagword 2"];
        _reader.Measure = family =>
            family.StartsWith("flagword", StringComparison.Ordinal)
                ? throw new InvalidOperationException(family)
                : true;

        Assert.Equal(["Mock A", "Mock B"], Find());

        var line = Assert.Single(_services.App.Recent.Snapshot());
        Assert.Contains("2 fonts", line, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_result_is_kept_for_the_next_dialog()
    {
        var first = Find();

        var next = new FakePreferencesView();
        _list.Fill(next);

        Assert.Same(first, next.Fonts);
        Assert.Single(_reader.Measured);
    }

    [Fact]
    public void A_list_that_cannot_be_read_leaves_the_dialog_usable_and_is_read_again()
    {
        _reader.Installed = () => throw new InvalidOperationException("mock");
        Assert.Empty(Find());

        _reader.Installed = () => ["Mock A"];
        Assert.Equal(["Mock A"], Find());
    }

    [Fact]
    public async Task The_end_of_the_dialog_stops_the_work()
    {
        var measures = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var ended = new ManualResetEventSlim();
        _reader.Installed = () => ["Mock A", "Mock B", "Mock C"];
        _reader.Measure = _ =>
        {
            measures.TrySetResult();
            return ended.Wait(TestSettings.Bound);
        };
        var dialog = new FakePreferencesView();
        _list.Fill(dialog);
        await measures.Task.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);

        dialog.Close();
        ended.Set();
        _services.Ui.RunNext();

        Assert.Null(dialog.Fonts);
        Assert.Equal(["Mock A"], _reader.Measured);
        // What was found until then is not the whole list.
        Assert.Equal(["Mock A", "Mock B", "Mock C"], Find());
    }

    [Fact]
    public async Task After_the_exit_the_dialog_gets_an_empty_list()
    {
        await _services.App.Workers.CloseAsync(TestSettings.Bound);
        var dialog = new FakePreferencesView();

        _list.Fill(dialog);

        Assert.Empty(dialog.Fonts!);
    }

    private IReadOnlyList<string> Find()
    {
        var dialog = new FakePreferencesView();
        _list.Fill(dialog);
        _services.Ui.RunUntil(() => dialog.Fonts is not null);
        return dialog.Fonts!;
    }
}
