using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using QPortico.App.Hosts;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace QPortico.Launcher.Tests;

/// <summary>The rules in <c>docs/architecture-rules.md</c>.</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly _core = Shipped.Core;

    private static readonly Assembly _app = Shipped.App;

    private static readonly Assembly _ui = Shipped.Ui;

    private static readonly Assembly _ssh = Shipped.Ssh;

    private static readonly Assembly _terminal = Shipped.Terminal;

    /// <summary>The replaceable parts.</summary>
    private static readonly Assembly[] _parts = [_ssh, _terminal];

    /// <summary>The libraries that only one part may use.</summary>
    private static readonly (Assembly Part, string Library)[] _libraries =
    [
        (_ssh, "BouncyCastle.Cryptography"),
        (_ui, "SkiaSharp"),
    ];

    private static readonly Assembly[] _shipped = Shipped.All;

    private static readonly Architecture _architecture = new ArchLoader()
        .LoadAssemblies(_shipped)
        .Build();

    private static readonly string[] _secrets = ["password", "passphrase", "secret", "token"];

    private const BindingFlags _members =
        BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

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

    /// <summary>Another program can then take the folder as it is.</summary>
    [Fact]
    public void The_secret_field_stands_alone() =>
        Check(
            Types()
                .That()
                .ResideInNamespace("QPortico.Ui.Secrets")
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(
                    @"^QPortico\.(?!(Core\.(Security|Util\.Os)|Ui\.Secrets)$)"
                )
        );

    [Fact]
    public void Sessions_do_not_depend_on_controllers() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QPortico\.App\.Session(\.|$)")
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QPortico\.App\.Controller(\.|$)")
        );

    [Fact]
    public void Saved_hosts_do_not_depend_on_controllers_or_views() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QPortico\.App\.Hosts(\.|$)")
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QPortico\.App\.(Controller|View)(\.|$)")
        );

    /// <summary>The files of the list are plain text.</summary>
    [Fact]
    public void Saved_hosts_have_no_place_for_a_secret()
    {
        var names = typeof(SavedHost)
            .Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(SavedHost).Namespace)
            .SelectMany(type => type.GetMembers(_members))
            .Select(member => member.Name)
            .ToList();

        Assert.Contains(nameof(HostSettings.User), names);
        Assert.DoesNotContain(names, IsSecret);
    }

    [Theory]
    [InlineData("Password", true)]
    [InlineData("set_KeyPassphrase", true)]
    [InlineData("ApiToken", true)]
    [InlineData("SecretNames", true)]
    [InlineData("User", false)]
    public void A_name_says_that_it_is_a_secret(string name, bool expected) =>
        Assert.Equal(expected, IsSecret(name));

    private static bool IsSecret(string name) =>
        _secrets.Any(each => name.Contains(each, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Only_the_launcher_references_a_part()
    {
        var parts = _parts.Select(part => part.GetName().Name).ToHashSet();

        var references = _shipped
            .Where(assembly => assembly != typeof(Program).Assembly)
            .SelectMany(assembly => References(assembly).Where(parts.Contains));

        Assert.Empty(references);
    }

    [Fact]
    public void A_part_references_no_other_module_than_core()
    {
        var references = _parts.SelectMany(part =>
            References(part)
                .Where(name => name.StartsWith("QPortico.", StringComparison.Ordinal))
                .Where(name => name != "QPortico.Core")
        );

        Assert.Empty(references);
    }

    [Fact]
    public void A_library_is_referenced_only_by_its_part()
    {
        foreach (var (part, library) in _libraries)
        {
            // The part itself is checked too, so a renamed library does not disable the rule.
            Assert.Equal([part], _shipped.Where(each => References(each).Contains(library)));
        }
    }

    [Fact]
    public void A_part_shows_no_library_type()
    {
        var shown = _libraries.SelectMany(entry =>
            entry
                .Part.GetExportedTypes()
                .SelectMany(type => Signature(type).Select(used => (type, used)))
                .Where(pair => pair.used.Assembly.GetName().Name == entry.Library)
                .Select(pair => $"{pair.type} shows {pair.used}")
        );

        Assert.Empty(shown);
    }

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
    public void Native_calls_stay_in_platform_namespaces()
    {
        var outside = _shipped
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !IsPlatformNamespace(type.Namespace))
            .SelectMany(type => type.GetMethods(Shipped.Declared))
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

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name!);

    /// <summary>The types a caller of a public type sees, type arguments included.</summary>
    private static IEnumerable<System.Type> Signature(System.Type type)
    {
        const BindingFlags all =
            BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.Public
            | BindingFlags.NonPublic;
        var methods = type.GetMembers(all)
            .OfType<MethodBase>()
            .Where(method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);
        var fields = type.GetFields(all)
            .Where(field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly);
        return type.GetInterfaces()
            .Append(type.BaseType)
            .Concat(
                methods.SelectMany(method => method.GetParameters()).Select(p => p.ParameterType)
            )
            .Concat(methods.OfType<MethodInfo>().Select(method => method.ReturnType))
            .Concat(fields.Select(field => field.FieldType))
            .OfType<System.Type>()
            .SelectMany(Parts);
    }

    private static IEnumerable<System.Type> Parts(System.Type type) =>
        type.HasElementType
            ? Parts(type.GetElementType()!)
            : type.GetGenericArguments().SelectMany(Parts).Append(type);

    private static void Check(IArchRule rule) => rule.Check(_architecture);
}
