using System.Reflection;
using Mono.Cecil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on what the terminal may use. It is also run on
/// <see cref="TerminalRuleSamples"/>, which breaks it.
/// </summary>
public sealed class TerminalRules
{
    [Fact]
    public void The_terminal_uses_only_net_and_core() => Assert.Empty(Foreign(Shipped.Terminal));

    [Fact]
    public void The_rule_finds_every_use_in_the_samples()
    {
        var found = Foreign(typeof(TerminalRuleSamples).Assembly);

        Assert.Superset(
            new HashSet<string>
            {
                "Avalonia.Media.ConicGradientBrush",
                "Avalonia.Media.DashStyle",
                "Avalonia.Media.EllipseGeometry",
                "Avalonia.Media.PolylineGeometry",
                "Avalonia.Media.SkewTransform",
            },
            found
        );
    }

    /// <summary>
    /// Returns the types from other assemblies than .NET and the core. The table it reads has each type
    /// that a signature, an attribute or code names, the bodies of <c>async</c> methods included.
    /// </summary>
    private static HashSet<string> Foreign(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        var used = module.GetTypeReferences().ToList();
        Assert.Contains(used, type => type.Scope.Name == "QPortico.Core");
        return
        [
            .. used.Where(type =>
                    type.Scope.Name != "QPortico.Core"
                    && !type.Scope.Name.StartsWith("System.", StringComparison.Ordinal)
                )
                .Select(type => type.FullName),
        ];
    }
}
