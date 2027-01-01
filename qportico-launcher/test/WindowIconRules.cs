using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> that every window has the program's icon. It is
/// also run on <see cref="WindowIconSamples"/>, which break it.
/// </summary>
public sealed class WindowIconRules
{
    private const string _window = "Avalonia.Controls.Window";
    private const string _icon = "avares://QPortico.Ui.Avalonia/icons/qportico.ico";

    [Fact]
    public void Every_window_has_the_icon()
    {
        var windows = Windows(Shipped.Ui);

        Assert.Contains("MainWindow", windows.Select(window => window.Name));
        Assert.Contains("ConnectDialog", windows.Select(window => window.Name));
        Assert.Empty(Shipped.All.SelectMany(Defects));
    }

    [Fact]
    public void The_rule_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            [
                "InheritsNone: no icon",
                "MakesPlain: a window without a class of its own",
                "MakesPlainInAsync: a window without a class of its own",
                "None: no icon",
                "Other: no icon",
            ],
            Defects(typeof(WindowIconSamples).Assembly)
                .Select(defect => defect[(defect.LastIndexOf('.') + 1)..])
                .Order(StringComparer.Ordinal)
        );

    private static IEnumerable<string> Defects(Assembly assembly) =>
        Windows(assembly)
            .Where(window => !window.HasIcon)
            .Select(window => $"{window.Name}: no icon")
            .Concat(
                CompiledCode
                    .Read(assembly, methods =>
                        methods.Where(MakesPlain).Select(CompiledCode.Source)
                    )
                    .Select(method => $"{method}: a window without a class of its own")
            );

    private static IReadOnlyList<(string Name, bool HasIcon)> Windows(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypes()
                .Where(type => Line(type).Any(each => each.BaseType?.FullName == _window))
                .Select(type => (type.Name, Line(type).Any(SetsIcon))),
        ];
    }

    /// <summary>A type and its base types in the same assembly.</summary>
    private static IEnumerable<TypeDefinition> Line(TypeDefinition type)
    {
        for (var each = type; each is not null; each = each.BaseType as TypeDefinition)
        {
            yield return each;
        }
    }

    /// <summary>A view file is compiled into a method of its class.</summary>
    private static bool SetsIcon(TypeDefinition type) =>
        type
            .Methods.Where(method => method.HasBody)
            .Any(method =>
                method.Body.Instructions.Any(each =>
                    each.Operand is MethodReference { Name: "set_Icon" } called
                    && called.DeclaringType.FullName == _window
                )
                && method.Body.Instructions.Any(each =>
                    each.Operand is string text && text == _icon
                )
            );

    private static bool MakesPlain(MethodDefinition method) =>
        method.Body.Instructions.Any(each =>
            each.OpCode == OpCodes.Newobj
            && each.Operand is MethodReference { DeclaringType.FullName: _window }
        );
}
