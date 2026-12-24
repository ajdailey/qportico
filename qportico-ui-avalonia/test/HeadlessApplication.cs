using Avalonia;
using Avalonia.Headless;
using QPortico.Ui.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessApplication))]

namespace QPortico.Ui.Tests;

public static class HeadlessApplication
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<QPorticoApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
