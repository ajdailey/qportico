using System.Reflection;
using Mono.Cecil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on moving bytes in a vector. Every result stays right when it is
/// broken, so no other test shows it. It is also run on <see cref="VectorRuleSamples"/>, which breaks it.
/// </summary>
public sealed class VectorRules
{
    [Fact]
    public void Bytes_are_moved_by_one_method_that_asks_the_processor() =>
        Assert.Equal(
            ["QPortico.Ssh.Client.Crypto.Vectors#Shuffle"],
            Shipped.All.SelectMany(ByteShuffles)
        );

    [Fact]
    public void The_rule_finds_every_sample_that_breaks_it()
    {
        var samples = $"{typeof(VectorRuleSamples).FullName}#";

        Assert.Equal(
            typeof(VectorRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => method.Name)
                .Where(name => name.StartsWith("Moves", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            ByteShuffles(typeof(VectorRuleSamples).Assembly)
                .Where(method => method.StartsWith(samples, StringComparison.Ordinal))
                .Select(method => method[samples.Length..])
                .Order(StringComparer.Ordinal)
        );
    }

    private static IReadOnlyList<string> ByteShuffles(Assembly assembly) =>
        CompiledCode.MethodsWith(assembly, body =>
            body.Instructions.Any(instruction =>
                instruction.Operand
                    is MethodReference
                    {
                        Name: "Shuffle",
                        DeclaringType.FullName: "System.Runtime.Intrinsics.Vector128",
                        ReturnType: GenericInstanceType type,
                    }
                && type.GenericArguments[0].FullName is ("System.Byte" or "System.SByte")
            )
        );
}
