using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on copies of a key in Argon2. An array outside of
/// <c>SecretWords</c> is neither pinned nor cleared, and the tests on clearing do not see it. It is also run
/// on <see cref="KeyCopyRuleSamples"/>, which breaks it.
/// </summary>
public sealed class KeyCopyRules
{
    private const string _argon2 =
        @"^QPortico\.Ssh\.Client\.Crypto\.(Argon2\w*|Blake2b|LaneCrew|SecretWords|VectorForm|Vectors)#";

    /// <summary>Types of .NET that keep numbers in an array of their own.</summary>
    private const string _collections =
        @"^System\.(Collections\.(?!Generic\.EqualityComparer)|IO\.\w+Stream$|Buffers\.(ArrayPool|MemoryPool|ArrayBufferWriter))";

    /// <summary>Only those of <c>SecretWords</c> hold numbers; the others hold objects.</summary>
    [Fact]
    public void Only_the_type_for_secrets_makes_and_keeps_an_array_of_numbers() =>
        Assert.Equal(
            [
                "Argon2Memory#.ctor",
                "Argon2Memory#_parts",
                "LaneCrew#.ctor",
                "LaneCrew#_helpers",
                "SecretWords#.ctor",
                "SecretWords#_words",
            ],
            Copies(Shipped.Ssh)
                .Where(site => Regex.IsMatch(site, _argon2))
                .Select(site => site["QPortico.Ssh.Client.Crypto.".Length..])
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_rule_finds_every_sample_that_breaks_it()
    {
        var samples = $"{typeof(KeyCopyRuleSamples).FullName}#Copies";

        Assert.Equal(
            typeof(KeyCopyRuleSamples)
                .GetMembers(Shipped.Declared)
                .Select(member => $"{typeof(KeyCopyRuleSamples).FullName}#{member.Name}")
                .Where(name => name.StartsWith(samples, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            Copies(typeof(KeyCopyRuleSamples).Assembly)
                .Where(site => site.StartsWith(samples, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
        );
    }

    private static IEnumerable<string> Copies(Assembly assembly) =>
        CompiledCode
            .MethodsWith(assembly, body => body.Instructions.Any(MakesArray))
            // An array that is handed over is made elsewhere, but stays as long as its field.
            .Union(CompiledCode.Fields(assembly, type => type is ArrayType));

    private static bool MakesArray(Instruction instruction) =>
        instruction.OpCode == OpCodes.Newarr
        || (
            instruction.Operand is MethodReference target
            && (
                target.ReturnType is ArrayType
                // A clone comes as an object.
                || target.Name == "Clone"
                || Regex.IsMatch(target.DeclaringType.FullName, _collections)
            )
        );
}
