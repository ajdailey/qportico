using Avalonia;
using Avalonia.Headless;
using QPortico.Core.Util.Os;
using QPortico.Ui.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessApplication))]

namespace QPortico.Ui.Tests;

/// <summary>The application of the tests. It draws for real, so a test can look at pixels.</summary>
public static class HeadlessApplication
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // As the program does.
        Assert.Null(OsTraits.Current.LoadAhead(QPorticoApplication.TextLibrary));
        return AppBuilder
            .Configure<QPorticoApplication>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
