using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using QPortico.Core.Security;
using QPortico.Core.Util.Os;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on passwords that need more than the name of a
/// call. Each is also run on <see cref="SecretRuleSamples"/>, which breaks it.
/// </summary>
public sealed class SecretRules
{
    private const string _loop = "StartWithClassicDesktopLifetime";

    [Fact]
    public void Every_ui_loop_runs_inside_the_secure_keyboard()
    {
        var loops = Loops(typeof(Program).Assembly);

        Assert.Equal(["Gui.Run", "StartFailure.ShowWindow"], loops.Select(loop => loop.Method));
        Assert.All(loops, loop => Assert.Null(loop.Defect));
    }

    [Fact]
    public void The_rule_on_the_ui_loop_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            [
                "AllowedLoop: ",
                "AllowedLoopWithCatch: ",
                "AllowedOtherEnd: ",
                "EndsAsDisposable: it ends before the loop",
                "EndsBeforeTheLoop: it ends before the loop",
                "EndsInALambdaScope: it ends before the loop",
                "EndsInsideBeforeTheLoop: it ends before the loop",
                "EndsOnlyWithoutFailure: no finally around the loop ends it",
                "EndsSomethingElse: no finally around the loop ends it",
                "StartsAfterTheLoop: no start before the loop",
                "StartsNever: no start before the loop",
            ],
            Loops(typeof(SecretRuleSamples).Assembly)
                .Select(loop => $"{loop.Method.Split('.')[1]}: {loop.Defect}")
                .Order(StringComparer.Ordinal)
        );

    /// <summary><c>AnswerField</c> makes one from the answer to a question that is no secret.</summary>
    [Fact]
    public void No_control_s_string_becomes_a_secret() =>
        Assert.Equal(["AnswerField.Open"], Shipped.All.SelectMany(SecretsFromControls).Distinct());

    [Fact]
    public void The_rule_on_strings_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            typeof(SecretRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => $"{nameof(SecretRuleSamples)}.{method.Name}")
                .Where(name => name.Contains(".Copies", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            SecretsFromControls(typeof(SecretRuleSamples).Assembly)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    /// <summary>
    /// Finds methods, with their lambdas and <c>async</c> bodies, that read text of a control and
    /// make a <see cref="SecretText"/>. A text handed on to another method first is not found.
    /// </summary>
    private static IEnumerable<string> SecretsFromControls(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .GroupBy(CompiledCode.Source)
                .Where(source =>
                {
                    var used = source.SelectMany(Members).ToList();
                    return used.Exists(IsSecretFromText) && used.Exists(IsTextOfControl);
                })
                .Select(source => source.Key)
        );

    private static bool IsSecretFromText(MemberReference member) =>
        member.Name == ".ctor" && member.DeclaringType.FullName == typeof(SecretText).FullName;

    /// <summary>A type that is not nested has no declaring type.</summary>
    private static bool IsTextOfControl(MemberReference member) =>
        member.DeclaringType?.FullName.StartsWith("Avalonia.", StringComparison.Ordinal) == true
        && member switch
        {
            MethodReference method => method.Name.StartsWith("get_", StringComparison.Ordinal)
                && method.ReturnType.FullName == "System.String",
            FieldReference field => field.Name.EndsWith("TextProperty", StringComparison.Ordinal),
            _ => false,
        };

    private static IEnumerable<MemberReference> Members(MethodDefinition method) =>
        method.Body.Instructions.Select(each => each.Operand).OfType<MemberReference>();

    private static IReadOnlyList<(string Method, string? Defect)> Loops(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .Select(method =>
                    (
                        Method: method,
                        Loop: method.Body.Instructions.FirstOrDefault(each =>
                            each.Operand is MethodReference { Name: _loop }
                        )
                    )
                )
                .Where(each => each.Loop is not null)
                .Select(each => (CompiledCode.Source(each.Method), Defect(each.Method, each.Loop!)))
        );

    private static string? Defect(MethodDefinition method, Instruction loop)
    {
        var start = method.Body.Instructions.FirstOrDefault(each =>
            each.Operand is MethodReference { Name: nameof(SecureKeyboard.Start) } called
            && called.DeclaringType.FullName == typeof(SecureKeyboard).FullName
        );
        if (start is null || start.Offset > loop.Offset)
        {
            return "no start before the loop";
        }
        // The result goes into a local variable, or into a field where a lambda uses it.
        var kept = Place(start.Next);
        if (kept is not null && IsEndedBetween(start, loop, kept))
        {
            return "it ends before the loop";
        }
        var ends = method.Body.ExceptionHandlers.Any(handler =>
            handler.HandlerType == ExceptionHandlerType.Finally
            && handler.TryStart.Offset > start.Offset
            && handler.TryStart.Offset <= loop.Offset
            && handler.TryEnd.Offset > loop.Offset
            && Ends(handler, kept)
        );
        return ends ? null : "no finally around the loop ends it";
    }

    /// <summary>
    /// Looks for <c>Dispose</c> on the kept variable. An end in another method, or through another
    /// variable, is not found.
    /// </summary>
    private static bool IsEndedBetween(Instruction start, Instruction loop, object kept)
    {
        for (var each = start.Next; each is not null && each != loop; each = each.Next)
        {
            if (each.Operand is not MethodReference { Name: "Dispose" })
            {
                continue;
            }
            var before = each.Previous;
            // The test for null of "?." stands between the variable and the call.
            while (before.OpCode.Code is Code.Dup or Code.Pop or Code.Brtrue_S or Code.Br_S)
            {
                before = before.Previous;
            }
            if (Equals(Place(before), kept))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Ends(ExceptionHandler handler, object? kept)
    {
        var body = new List<Instruction>();
        for (var each = handler.HandlerStart; each != handler.HandlerEnd; each = each.Next)
        {
            body.Add(each);
        }
        return kept is not null
            && body.Exists(each => Equals(Place(each), kept))
            && body.Exists(each => each.Operand is MethodReference { Name: "Dispose" });
    }

    /// <summary>The variable or field an instruction reads or writes, or null.</summary>
    private static object? Place(Instruction instruction) =>
        instruction.OpCode.Code switch
        {
            Code.Stloc_0 or Code.Ldloc_0 => 0,
            Code.Stloc_1 or Code.Ldloc_1 => 1,
            Code.Stloc_2 or Code.Ldloc_2 => 2,
            Code.Stloc_3 or Code.Ldloc_3 => 3,
            Code.Stloc_S or Code.Ldloc_S or Code.Stloc or Code.Ldloc => (
                (VariableDefinition)instruction.Operand
            ).Index,
            Code.Stfld or Code.Ldfld => ((FieldReference)instruction.Operand).FullName,
            _ => null,
        };
}
