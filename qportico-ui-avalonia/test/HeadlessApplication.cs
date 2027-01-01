using Avalonia;
using Avalonia.Headless;
using QPortico.Core.Util.Os;
using QPortico.Ui.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessApplication))]

namespace QPortico.Ui.Tests;

/// <summary>The application of the tests. It draws for real, so a test can look at pixels.</summary>
public static class HeadlessApplication
{
    private static readonly AvaloniaHeadlessPlatformOptions _options = new()
    {
        UseHeadlessDrawing = false,
    };

    /// <summary>
    /// Makes each list, menu and flyout that opens now a window of its own, as on the three systems. The headless
    /// platform otherwise draws them into the window below, where their keys take another way.
    /// </summary>
    /// <param name="open">Opens them, without an await: the setting is for all tests.</param>
    internal static void WithPopupWindows(Action open)
    {
        _options.OverlayPopups = false;
        try
        {
            open();
        }
        finally
        {
            _options.OverlayPopups = true;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        // As the program does.
        Assert.Null(OsTraits.Current.LoadAhead(QPorticoApplication.TextLibrary));
        return AppBuilder
            .Configure<QPorticoApplication>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(_options);
    }
}
