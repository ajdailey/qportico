using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QPortico.Launcher.Tests;

/// <summary>A call or a use of a field in the compiled code.</summary>
/// <param name="Type">The full name of the outermost type that makes it.</param>
/// <param name="Method">
/// The method of the source that makes it, also from a lambda, a local function or an
/// <c>async</c> body.
/// </param>
/// <param name="Target">What it uses, as <c>Namespace.Type::Member</c>.</param>
internal sealed record CompiledCall(string Type, string Method, string Target)
{
    /// <summary>The caller without the program's namespace, as <c>App.Log.UiActivity#Run</c>.</summary>
    internal string Site => $"{Type["QPortico.".Length..]}#{Method}";
}

/// <summary>Reads the calls of an assembly, where a rule on names in the source would miss some.</summary>
internal static partial class CompiledCode
{
    /// <summary>
    /// Returns every call, object creation, method reference and use of a field. Left out is the
    /// <c>GetResult</c> each <c>await</c> becomes, which runs once the task is complete.
    /// </summary>
    internal static IReadOnlyList<CompiledCall> Calls(Assembly assembly)
    {
        return Read(assembly, methods =>
            methods.SelectMany(method =>
                Targets(method)
                    .Select(target => new CompiledCall(
                        Outermost(method.DeclaringType).FullName,
                        Named(method),
                        target
                    ))
            )
        );
    }

    /// <summary>Looks at every method with a body.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="find">Returns what it finds.</param>
    internal static IReadOnlyList<T> Read<T>(
        Assembly assembly,
        Func<IEnumerable<MethodDefinition>, IEnumerable<T>> find
    )
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. find(
                module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody)
            ),
        ];
    }

    /// <summary>Returns the methods that reserve memory on the stack, as <c>Namespace.Type#Method</c>.</summary>
    internal static IReadOnlyList<string> StackMemory(Assembly assembly) =>
        MethodsWith(assembly, body =>
            body.Instructions.Any(each => each.OpCode == OpCodes.Localloc)
        );

    /// <summary>Returns the methods whose code matches, as <c>Namespace.Type#Method</c>.</summary>
    internal static IReadOnlyList<string> MethodsWith(
        Assembly assembly,
        Func<Mono.Cecil.Cil.MethodBody, bool> matches
    ) =>
        Sites(assembly, type =>
            type.Methods.Where(method => method.HasBody && matches(method.Body)).Select(Named)
        );

    /// <summary>
    /// Returns the fields and properties whose type matches, as <c>Namespace.Type#Field</c>. A variable that an
    /// <c>async</c> body keeps has the name of the method: a Debug build keeps every variable in a field, a
    /// Release build only those that live through an <c>await</c>.
    /// </summary>
    internal static IReadOnlyList<string> Fields(
        Assembly assembly,
        Func<TypeReference, bool> matches
    ) =>
        Sites(assembly, type =>
            type.Fields.Where(field => matches(field.FieldType))
                .Select(field =>
                    AsyncBody().Match(type.Name) is { Success: true } method
                        ? method.Groups[1].Value
                    : SourceName().Match(field.Name) is { Success: true } name
                        ? name.Groups[1].Value
                    : field.Name
                )
        );

    private static IReadOnlyList<string> Sites(
        Assembly assembly,
        Func<TypeDefinition, IEnumerable<string>> members
    )
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypes()
                .SelectMany(type =>
                    members(type).Select(member => $"{Outermost(type).FullName}#{member}")
                )
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>The method of the source, as <see cref="CompiledCall.Site"/> writes it.</summary>
    internal static string SiteOf(MethodDefinition method) =>
        $"{Outermost(method.DeclaringType).FullName["QPortico.".Length..]}#{Named(method)}";

    /// <summary>The method of the source, as <c>Type.Method</c>.</summary>
    internal static string Source(MethodDefinition method) =>
        $"{Outermost(method.DeclaringType).Name}.{Named(method)}";

    /// <summary>
    /// Names what an instruction uses. <c>ToString</c> on a structure is a call of
    /// <c>System.Object</c> behind a prefix with the type.
    /// </summary>
    private static string Target(Instruction instruction)
    {
        var target = (MemberReference)instruction.Operand;
        var type =
            target.DeclaringType.FullName == "System.Object"
            && instruction.Previous is { OpCode.Code: Code.Constrained, Operand: TypeReference own }
                ? own
                : target.DeclaringType;
        return $"{type.FullName}::{target.Name}";
    }

    private static List<string> Targets(MethodDefinition method)
    {
        var targets = method
            .Body.Instructions.Where(each => each.Operand is MethodReference or FieldReference)
            .Select(Target)
            .ToList();
        if (IsAsyncBody(method))
        {
            // An await asks IsCompleted once before its GetResult; a call that blocks does not.
            var awaits = targets.Count(target => AwaiterMember(target) == "get_IsCompleted");
            for (; awaits > 0; awaits--)
            {
                targets.RemoveAt(targets.FindIndex(target => AwaiterMember(target) == "GetResult"));
            }
        }
        return targets;
    }

    private static bool IsAsyncBody(MethodDefinition method) =>
        method.Name == "MoveNext"
        && method.DeclaringType.Interfaces.Any(each =>
            each.InterfaceType.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine"
        );

    private static string? AwaiterMember(string target) =>
        Awaiter().Match(target) is { Success: true } found ? found.Groups[1].Value : null;

    private static string Named(MethodDefinition method)
    {
        var name = SourceName().Match(method.Name);
        for (var type = method.DeclaringType; !name.Success && type is not null; )
        {
            name = SourceName().Match(type.Name);
            type = type.DeclaringType;
        }
        return name.Success ? name.Groups[1].Value : method.Name;
    }

    private static TypeDefinition Outermost(TypeDefinition type) =>
        type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    [GeneratedRegex(@"^System\.Runtime\.CompilerServices\.[^:]*Awaiter[^:]*::(\w+)$")]
    private static partial Regex Awaiter();

    /// <summary>The type the compiler makes from an <c>async</c> method or an iterator.</summary>
    [GeneratedRegex(@"^<(\w+)>d")]
    private static partial Regex AsyncBody();

    /// <summary>The compiler names what it makes from a method <c>&lt;Method&gt;</c> and a suffix.</summary>
    [GeneratedRegex(@"<(\.?\w+)>")]
    private static partial Regex SourceName();
}
