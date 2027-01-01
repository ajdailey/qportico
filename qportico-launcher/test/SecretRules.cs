using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using QPortico.App.Connection;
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

    private const string _readOfSecret =
        @"^QPortico\.(Core\.Security\.SecretText|Ui\.Secrets\.SecretBuffer)::get_(Span|Memory)$";

    private const string _stringOfCharacters =
        @"^System\.(String::(\.ctor|Concat|Create)|(ReadOnly)?(Span|Memory)`1<System\.Char>::ToString|Text\.StringBuilder::|Runtime\.CompilerServices\.DefaultInterpolatedStringHandler::)";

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
                "AllowedLoopBeforeRemoteBus: ",
                "AllowedLoopWithCatch: ",
                "AllowedLoopWithoutRemoteBus: ",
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

    /// <summary>The toolkit connects to what the environment names, also for the window of a failed start.</summary>
    [Fact]
    public void Every_ui_loop_runs_after_the_remote_buses_are_refused() =>
        Assert.Empty(LoopsWithRemoteBuses(typeof(Program).Assembly));

    [Fact]
    public void The_rule_on_remote_buses_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            Loops(typeof(SecretRuleSamples).Assembly)
                .Select(loop => loop.Method)
                .Where(site => !site.EndsWith("WithoutRemoteBus", StringComparison.Ordinal)),
            LoopsWithRemoteBuses(typeof(SecretRuleSamples).Assembly)
        );

    /// <summary>A program of the user gets the buses as the system named them.</summary>
    [Fact]
    public void The_environment_for_programs_is_read_before_the_buses_are_refused() =>
        Assert.Equal(
            [nameof(LocalComputer.Environment), nameof(OsTraits.RefuseRemoteBuses)],
            CompiledCode
                .Calls(typeof(Program).Assembly)
                .Where(call => call.Site == "Launcher.Gui#Run")
                .Select(call => call.Target.Split("::")[1])
                .Where(name =>
                    name is nameof(LocalComputer.Environment) or nameof(OsTraits.RefuseRemoteBuses)
                )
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
    /// <c>HttpProxy</c> makes strings of the address and the user name, and encodes the password into a cleared
    /// buffer. A new name here needs a review.
    /// </summary>
    [Fact]
    public void Only_the_listed_methods_read_a_secret_and_make_a_string() =>
        Assert.Equal(
            ["Ssh.Client.Proxy.HttpProxy#Write"],
            Shipped.All.SelectMany(StringsFromSecrets).Distinct()
        );

    [Fact]
    public void The_rule_on_strings_of_secrets_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            typeof(SecretRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => $"Launcher.Tests.{nameof(SecretRuleSamples)}#{method.Name}")
                .Where(name => name.Contains("#Makes", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            StringsFromSecrets(typeof(SecretRuleSamples).Assembly)
                .Where(name => name.Contains(nameof(SecretRuleSamples), StringComparison.Ordinal))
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

    /// <summary>
    /// Finds methods, with their lambdas and <c>async</c> bodies, that read the characters of a secret and make
    /// a string of characters. Characters handed on to another method first are not found.
    /// </summary>
    private static IEnumerable<string> StringsFromSecrets(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            // The runner of the tests adds types of other names.
            .Where(call => call.Type.StartsWith("QPortico.", StringComparison.Ordinal))
            .GroupBy(call => call.Site)
            .Where(source =>
                source.Any(call => Regex.IsMatch(call.Target, _readOfSecret))
                && source.Any(call => Regex.IsMatch(call.Target, _stringOfCharacters))
            )
            .Select(source => source.Key);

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

    private static IReadOnlyList<string> LoopsWithRemoteBuses(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .Where(method =>
                    method
                        .Body.Instructions.Select(each => (each.Operand as MethodReference)?.Name)
                        .FirstOrDefault(name => name is _loop or nameof(OsTraits.RefuseRemoteBuses))
                    == _loop
                )
                .Select(CompiledCode.Source)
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
