using System.Reflection;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace QPortico.Launcher.Tests;

/// <summary>The rules in <c>docs/architecture-rules.md</c>.</summary>
public sealed class ArchitectureTests
{
    private const BindingFlags _declared =
        BindingFlags.DeclaredOnly
        | BindingFlags.Static
        | BindingFlags.Instance
        | BindingFlags.Public
        | BindingFlags.NonPublic;

    private static readonly Assembly _core = typeof(Core.Util.Os.OsTraits).Assembly;

    private static readonly Assembly _app = typeof(App.Cli.CommandLine).Assembly;

    private static readonly Assembly _ui = typeof(Ui.MainWindow).Assembly;

    private static readonly Assembly[] _shipped = [_core, _app, _ui, typeof(Program).Assembly];

    private static readonly Architecture _architecture = new ArchLoader()
        .LoadAssemblies(_shipped)
        .Build();

    [Fact]
    public void Core_and_app_reference_no_toolkit_assembly()
    {
        var references = _core
            .GetReferencedAssemblies()
            .Concat(_app.GetReferencedAssemblies())
            .Select(reference => reference.Name!);

        Assert.DoesNotContain(references, name =>
            name.StartsWith("Avalonia", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Core_depends_on_no_other_module() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_core)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QPortico\.(App|Ui|Launcher)(\.|$)")
        );

    [Fact]
    public void App_does_not_depend_on_the_view_or_the_launcher() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_app)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QPortico\.(Ui|Launcher)(\.|$)")
        );

    [Fact]
    public void The_view_does_not_depend_on_controllers() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_ui)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QPortico\.App\.Controller(\.|$)")
        );

    [Fact]
    public void Only_the_os_seam_reads_the_operating_system() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QPortico\.")
                .And()
                .DoNotResideInNamespace("QPortico.Core.Util.Os")
                .Should()
                .NotDependOnAnyTypesThat()
                .HaveFullNameMatching(
                    @"^System\.(OperatingSystem|Runtime\.InteropServices\.RuntimeInformation)$"
                )
        );

    [Fact]
    public void Only_the_ui_dispatcher_posts_to_the_ui_thread() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QPortico\.")
                .And()
                .AreNot(typeof(Ui.AvaloniaUiDispatcher))
                .Should()
                .NotDependOnAnyTypesThat()
                .HaveFullNameMatching(@"^Avalonia\.Threading\.Dispatcher$")
        );

    [Fact]
    public void Only_the_workers_start_background_work() =>
        CheckCalls(
            @"^System\.(Threading\.(Tasks\.Task::Run|Tasks\.TaskFactory::StartNew|Thread::Start|ThreadPool::)|Timers\.)",
            typeof(Core.Concurrency.Workers)
        );

    [Fact]
    public void Nothing_blocks_on_a_task_but_the_exit() =>
        CheckCalls(
            @"^System\.(Threading\.Tasks\.Task(`1)?(<.*>)?::(Wait|WaitAll|WaitAny|get_Result)|Threading\.Thread::Sleep|Runtime\.CompilerServices\.TaskAwaiter(`1)?(<.*>)?::GetResult)",
            typeof(Program).Assembly.GetType("QPortico.Launcher.Gui")!,
            typeof(Core.Util.Os.WindowsTraits)
        );

    [Fact]
    public void Files_are_moved_and_deleted_through_the_os_seam() =>
        CheckCalls(
            @"^System\.IO\.(File::(Move|Delete|Replace)|FileInfo::(MoveTo|Delete|Replace)|Directory(Info)?::(Move|MoveTo|Delete)|FileSystemInfo::Delete)$",
            typeof(Core.Util.Os.UnixTraits),
            typeof(Core.Util.Os.WindowsTraits)
        );

    [Fact]
    public void Native_calls_stay_in_platform_namespaces()
    {
        var outside = _shipped
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !IsPlatformNamespace(type.Namespace))
            .SelectMany(type => type.GetMethods(_declared))
            .Where(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .Select(method => $"{method.DeclaringType}.{method.Name}");

        Assert.Empty(outside);
    }

    [Theory]
    [InlineData("QPortico.Core.Util.Os", true)]
    [InlineData("QPortico.Shell.Platform", true)]
    [InlineData("QPortico.Shell", false)]
    [InlineData("QPortico.PlatformNotes", false)]
    public void A_platform_namespace_is_named_by_its_last_part(string name, bool expected) =>
        Assert.Equal(expected, IsPlatformNamespace(name));

    private static bool IsPlatformNamespace(string? name) =>
        name is not null
        && (
            name == "QPortico.Core.Util.Os" || name.EndsWith(".Platform", StringComparison.Ordinal)
        );

    /// <summary>
    /// Reads the calls from the compiled code, where an <c>await</c> is a state machine that calls
    /// <c>GetResult</c> itself; those methods are skipped.
    /// </summary>
    private static void CheckCalls(string forbidden, params System.Type[] allowed)
    {
        var calls = _shipped.SelectMany(assembly =>
        {
            using var module = Mono.Cecil.ModuleDefinition.ReadModule(assembly.Location);
            return module
                .GetTypes()
                .Where(type => allowed.All(owner => owner.FullName != Owner(type)))
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody && method.Name != "MoveNext")
                .SelectMany(method =>
                    method
                        .Body.Instructions.Select(instruction => instruction.Operand)
                        .OfType<Mono.Cecil.MethodReference>()
                        .Select(call => $"{call.DeclaringType.FullName}::{call.Name}")
                        .Where(call => Regex.IsMatch(call, forbidden))
                        .Select(call => $"{method.FullName} calls {call}")
                )
                .ToList();
        });

        Assert.Empty(calls);
    }

    private static string Owner(Mono.Cecil.TypeDefinition type) =>
        type.DeclaringType is null ? type.FullName : Owner(type.DeclaringType);

    private static void Check(IArchRule rule) => rule.Check(_architecture);
}
