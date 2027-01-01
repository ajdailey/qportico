using System.Runtime.CompilerServices;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>
/// Prints the keyboard layout of macOS from the first thread of a process of its own, which the runner does not give to
/// a test: this assembly, started with a mark as its first argument.
/// </summary>
internal static class KeyboardProbe
{
    internal const string Mark = "--test-keyboard";

#pragma warning disable CA2255 // The runner's own entry point cannot be changed.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), Mark) is not (1 or 2))
        {
            return;
        }
        var layout = new MacKeyboardLayout();
        var table = layout.Table();
        for (var key = 0u; key < 128; key++)
        {
            if (table?[key] is { } signs)
            {
                Console.WriteLine($"{key} {signs.Alone} {signs.Shifted}");
            }
        }
        // The layout has not changed, so nothing is read again.
        Environment.Exit(table is not null && layout.Table() == table ? 0 : 1);
    }
}
