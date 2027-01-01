using Avalonia.Media;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code for <see cref="TerminalRules"/> that never runs. Each member uses a type of a library that no other
/// test uses.
/// </summary>
internal static class TerminalRuleSamples
{
    internal static DashStyle? InField { get; set; }

    internal static ConicGradientBrush? InSignature() => null;

    internal static object InBody() => new EllipseGeometry();

    internal static Func<object> InLambda() => () => new SkewTransform();

    internal static async Task<object> InAsync()
    {
        await Task.Yield();
        return new PolylineGeometry();
    }
}
