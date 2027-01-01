using Avalonia.Controls;
using Avalonia.Platform;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Windows that break the rule of <see cref="WindowIconRules"/> and are never shown.
/// <c>Allowed</c> breaks none.
/// </summary>
internal static class WindowIconSamples
{
    private const string _icons = "avares://QPortico.Ui.Avalonia/icons/";

    internal static Window MakesPlain() => new();

    internal static async Task<Window> MakesPlainInAsync()
    {
        await Task.Yield();
        return new Window { Title = "mock" };
    }

    internal sealed class None : Window;

    internal class Other : Window
    {
        internal Other() => Icon = new(AssetLoader.Open(new Uri($"{_icons}qportico-256.png")));
    }

    internal sealed class InheritsNone : Other;

    internal class Allowed : Window
    {
        internal Allowed() => Icon = new(AssetLoader.Open(new Uri($"{_icons}qportico.ico")));
    }

    internal sealed class AllowedByBase : Allowed;
}
