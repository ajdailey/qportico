using System.Reflection;
using System.Text.RegularExpressions;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on who may hold an object in place in memory, beyond the
/// <c>GCHandle</c> of <see cref="SecurityRules"/>. It is also run on <see cref="PinRuleSamples"/>, which
/// breaks it.
/// </summary>
public sealed class PinRules
{
    private const string _calls =
        @"^System\.((ReadOnly)?Memory`1(<.*>)?::Pin$|Buffers\.(IPinnable|MemoryHandle|MemoryManager`1(<.*>)?)::|Runtime\.InteropServices\.\w+GCHandle(`1(<.*>)?)?::)";

    [Fact]
    public void Memory_is_pinned_only_in_platform_namespaces() =>
        Assert.DoesNotContain(Shipped.All.SelectMany(Pins), method =>
            !Regex.IsMatch(method, @"^QPortico\.(Core\.Util\.Os|.*\.Platform)\.\w+#")
        );

    [Fact]
    public void The_rule_finds_every_sample_that_breaks_it()
    {
        var samples = $"{typeof(PinRuleSamples).FullName}#";

        Assert.Equal(
            typeof(PinRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => method.Name)
                .Where(name => name.StartsWith("Pins", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            Pins(typeof(PinRuleSamples).Assembly)
                .Where(method => method.StartsWith(samples, StringComparison.Ordinal))
                .Select(method => method[samples.Length..])
                .Order(StringComparer.Ordinal)
        );
    }

    private static IEnumerable<string> Pins(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(call => Regex.IsMatch(call.Target, _calls))
            .Select(call => $"{call.Type}#{call.Method}")
            // The compiler makes a pinned variable of each "fixed".
            .Union(
                CompiledCode.MethodsWith(assembly, body =>
                    body.Variables.Any(variable => variable.IsPinned)
                )
            );
}
