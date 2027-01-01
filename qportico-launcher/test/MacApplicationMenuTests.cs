using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Log;
using QPortico.Core.Util.Os;
using QPortico.Ui;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The application menu of macOS, in the toolkit's order: it initializes the application, reads its
/// menu and adds its own items, and then lets the application compose its windows. The items come
/// from the toolkit's own code; only the system's menu is missing.
/// </summary>
public sealed class MacApplicationMenuTests
{
    [AvaloniaFact]
    public void The_items_name_the_program()
    {
        var application = new QPorticoApplication { Os = new MacTraits() };
        application.Initialize();
        var menu = NativeMenu.GetMenu(application);
        Assert.NotNull(menu);

        AddToolkitItems(menu);
        application.OnFrameworkInitializationCompleted();
        QPortico.Ui.Platform.MacApplicationMenu.SetAbout(
            application,
            new NativeMenuItem("About QPortico")
        );

        Assert.Same(menu, NativeMenu.GetMenu(application));
        Assert.Equal(
            ["About QPortico", "Services", "Hide Others", "Show All", "Quit QPortico"],
            menu.Items.Where(item => item is not NativeMenuItemSeparator)
                .OfType<NativeMenuItem>()
                .Select(item => item.Header)
                // It names Application.Current, which is that of the tests.
                .Where(header => header != $"Hide {Application.Current!.Name}")
        );
    }

    [AvaloniaFact]
    public void Elsewhere_the_application_has_no_menu()
    {
        var application = new QPorticoApplication { Os = new LinuxTraits() };

        application.Initialize();
        application.OnFrameworkInitializationCompleted();

        Assert.Null(NativeMenu.GetMenu(application));
    }

    [AvaloniaFact]
    public void The_main_window_puts_About_into_the_menu_that_is_there()
    {
        var menu = new NativeMenu { new NativeMenuItem("mock") };
        NativeMenu.SetMenu(Application.Current!, menu);
        try
        {
            for (var window = 0; window < 2; window++)
            {
                _ = new MainWindow(new MacTraits(), new UiActivity(), NullLoggerFactory.Instance);
            }

            Assert.Same(menu, NativeMenu.GetMenu(Application.Current!));
            Assert.Equal(
                ["About QPortico", "mock"],
                menu.Items.OfType<NativeMenuItem>().Select(item => item.Header)
            );
        }
        finally
        {
            NativeMenu.SetMenu(Application.Current!, null);
        }
    }

    /// <summary>What the toolkit does when it reads the menu.</summary>
    private static void AddToolkitItems(NativeMenu menu)
    {
        var type = typeof(AvaloniaNativePlatformOptions).Assembly.GetType(
            "Avalonia.Native.AvaloniaNativeMenuExporter",
            throwOnError: true
        )!;
        type.GetMethod(
                    "PopulateStandardOSXMenuItems",
                    BindingFlags.Instance | BindingFlags.NonPublic
                )!
            .Invoke(RuntimeHelpers.GetUninitializedObject(type), [menu]);
    }
}
