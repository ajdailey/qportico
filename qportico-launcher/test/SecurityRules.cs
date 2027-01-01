using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on who may open files, start processes, load code
/// and use native memory. They read the compiled code. Each is also run on
/// <see cref="SecurityRuleSamples"/>, which breaks it.
/// </summary>
public sealed class SecurityRules
{
    private const string _files =
        @"^System\.IO\.(File|Directory|FileInfo|DirectoryInfo|FileStream|RandomAccess|FileSystemWatcher|MemoryMappedFiles\.MemoryMappedFile|Compression\.ZipFile\w*)::|^System\.IO\.Stream(Reader|Writer)::\.ctor\(System\.String|"
        + _byName;

    /// <summary>Calls of other libraries that open or write a file when they get its name.</summary>
    private const string _byName =
        @"^System\.Xml\.(XmlReader|XmlWriter|Linq\.X(Document|Element))::(Create|Load|Save)\(System\.String|^System\.Xml\.(XmlDocument::(Load|Save)|Xml(Text)?(Reader|Writer)::\.ctor)\(System\.String|^Avalonia\.(Media\.Imaging\.\w*Bitmap|Controls\.WindowIcon)::(\.ctor|Save)\(System\.String|^Avalonia\.Platform\.Storage\.IStorage(File|Folder)::(Open|Create)|^System\.Xml\.Xsl\.XslCompiledTransform::Load\(System\.String|^System\.Data\.Data(Set|Table)::(Read|Write|Infer)Xml(Schema)?\(System\.String|^System\.Security\.Cryptography\.X509Certificates\.X509(Certificate(2|2Collection|Loader)?::(\w+File|Import\(System\.String|\.ctor\(System\.String))";

    /// <summary>Calls that create something every account may read, whatever the caller wants.</summary>
    private const string _openCreations =
        @"^System\.IO\.(File::(WriteAll|AppendAll|AppendText|Create|Copy|OpenWrite|OpenHandle|Open\()|Directory(Info)?::Create|FileInfo::(Append|Copy|Create|Open)|Compression\.ZipFile\w*::(Extract|Create))|^System\.IO\.(StreamWriter::\.ctor\(System\.String|FileStream::\.ctor\(System\.String)|^System\.Xml\.(XmlWriter::Create|Linq\.X(Document|Element)::Save|XmlDocument::Save|XmlTextWriter::\.ctor)\(System\.String|^System\.Data\.Data(Set|Table)::WriteXml(Schema)?\(System\.String|^Avalonia\.(Media\.Imaging\.\w*Bitmap::Save\(System\.String|Platform\.Storage\.IStorage(File::OpenWrite|Folder::Create))";

    /// <summary>Calls that create a file others may read because its folder says so.</summary>
    private const string _folderAccess =
        @"^QPortico\.Core\.(Util\.Os\.\w+Traits::CreateWithFolderAccess|IO\.AtomicFile::WriteWithFolderAccess)\(";

    /// <summary>Calls that replace a file with what the program has in memory.</summary>
    private const string _replaces = @"^QPortico\.Core\.IO\.AtomicFile::Write\(";

    private const string _processes = @"^System\.Diagnostics\.Process(::Start|StartInfo::\.ctor)";

    private const string _shells =
        @"^System\.Diagnostics\.(ProcessStartInfo::(set_Arguments|set_UseShellExecute|\.ctor\(System\.String,System\.String\))|Process::Start\(System\.String,System\.String[,)])";

    private const string _certificates =
        @"^System\.Net\..*(CertificateValidationCallback|CertificateCustomValidationCallback|DangerousAcceptAny|ServicePointManager)|X509ChainPolicy::(set_(VerificationFlags|TrustMode)|get_CustomTrustStore)|X509Store::Add|^System\.Net\.Security\.SslCertificateTrust::|TlsClient::set_Policy";

    private const string _tls =
        @"^System\.Net\.Security\.(Ssl|Tls)|^System\.Security\.Cryptography\.X509Certificates\.X509Chain(Policy)?::";

    private const string _md5 =
        @"^System\.Security\.Cryptography\.(MD5|HMACMD5|HashAlgorithmName::(get_MD5|FromOid)|CryptoConfig::)|^Org\.BouncyCastle\..*MD5Digest::|^Org\.BouncyCastle\.Security\.(DigestUtilities|MacUtilities)::";

    private const string _native =
        @"^System\.Runtime\.(InteropServices\.((Marshal|NativeLibrary|NativeMemory|GCHandle)::|MemoryMarshal::(Get\w*Reference|Create\w*Span))|CompilerServices\.Unsafe::|Intrinsics\.\w+::(Load|Store))";

    private const string _dynamicCode =
        @"^System\.(Activator::CreateInstance\((System\.Type|System\.String)|Type::(GetType\(System\.String|InvokeMember)|Reflection\.(Assembly::(Load|UnsafeLoad)|Emit\.|MethodBase::Invoke|ConstructorInfo::Invoke)|Runtime\.Loader\.|Linq\.Expressions\..*::Compile)";

    /// <summary>Calls that turn JSON into objects of a type, or the other way.</summary>
    private const string _jsonObjects =
        @"^System\.Text\.Json\.(JsonSerializer|JsonSerializerOptions|Nodes\.\w+|Serialization\..*)::";

    private const string _names = @"^QPortico\.Core\.Logging\.SecretNames::\.ctor";

    /// <summary>A new name here needs a review of where its paths come from.</summary>
    private static readonly string[] _fileTypes =
    [
        "QPortico.Core.IO.AtomicFile",
        "QPortico.Core.IO.ConfiguredPath",
        "QPortico.Core.IO.SafePath",
        "QPortico.Core.IO.SteadyFile",
        "QPortico.Core.Config.SettingsLocation",
        // Looks for the files that an include of the user's configuration names.
        "QPortico.Core.Ssh.Config.ConfigFiles",
        "QPortico.Core.Logging.CrashLog",
        "QPortico.Core.Logging.LogFile",
        "QPortico.Core.Util.Os.LockedFile",
        "QPortico.Core.Util.Os.MacTraits",
        "QPortico.Core.Util.Os.UnixTraits",
        "QPortico.Core.Util.Os.WindowsAccess",
        "QPortico.Core.Util.Os.WindowsTraits",
        // Looks for the usual key files in the user's own SSH folder.
        "QPortico.App.Connection.LoginWays",
        // Lists the pipes in one fixed folder, and opens none.
        "QPortico.Ssh.Client.Agent.Platform.PageantPipes",
        "QPortico.Ssh.Client.HostKeys.KnownHostsFile",
        "QPortico.Ui.Platform.Desktop",
    ];

    [Fact]
    public void Files_are_opened_only_by_the_listed_types()
    {
        var callers = Find(Shipped.All, _files).Select(call => call.Type).Distinct().Order();

        // Equal, so the list holds only types that open files.
        Assert.Equal(_fileTypes.Order(), callers);
    }

    [Fact]
    public void Nothing_is_created_with_default_permissions() =>
        Assert.DoesNotContain(Find(Shipped.All, _openCreations), call =>
            call.Type
                is not (
                    "QPortico.Core.Util.Os.UnixTraits"
                    or "QPortico.Core.Util.Os.WindowsAccess"
                    or "QPortico.Core.Util.Os.WindowsTraits"
                )
        );

    /// <summary>A new name here needs a review of whether its file is the user's or the program's.</summary>
    [Fact]
    public void Only_a_picture_the_user_saves_gets_the_access_of_its_folder() =>
        Assert.Equal(
            ["QPortico.App.Controller.PictureExport", "QPortico.Core.IO.AtomicFile"],
            Find(Shipped.All, _folderAccess).Select(call => call.Type).Distinct().Order()
        );

    /// <summary>
    /// The settings folder can belong to several running programs. A write past the lock would undo the change of another
    /// one.
    /// </summary>
    [Fact]
    public void The_files_of_the_program_are_replaced_only_under_the_lock() =>
        Assert.Equal(
            ["QPortico.Core.IO.AtomicFile", "QPortico.Core.IO.SharedFile"],
            Find(Shipped.All, _replaces).Select(call => call.Type).Distinct().Order()
        );

    [Fact]
    public void Processes_start_only_in_platform_namespaces() =>
        Assert.DoesNotContain(Find(Shipped.All, _processes), call => !IsPlatform(call));

    [Fact]
    public void No_process_starts_through_a_shell_or_a_command_string() =>
        Assert.Empty(Find(Shipped.All, _shells));

    [Fact]
    public void The_system_checks_every_certificate() =>
        Assert.Empty(Find(Shipped.All, _certificates));

    /// <summary>It sets what the check may do; elsewhere a connection could go without that.</summary>
    [Fact]
    public void TLS_and_the_rules_of_its_check_are_in_one_class() =>
        Assert.Equal(
            ["QPortico.Ssh.Client.Crypto.TlsClient"],
            Find(Shipped.All, _tls).Select(call => call.Type).Distinct()
        );

    /// <summary>
    /// Two old kinds of key files, and HTTP Digest for proxies that have nothing better. A new name here needs a
    /// decision of the user.
    /// </summary>
    [Fact]
    public void MD5_is_used_only_where_a_format_leaves_no_choice() =>
        Assert.Equal(
            [
                "QPortico.Ssh.Client.Crypto.HttpDigest",
                "QPortico.Ssh.Client.Keys.LegacyPemKey",
                "QPortico.Ssh.Client.Keys.OlderDerivation",
            ],
            Find(Shipped.All, _md5).Select(call => call.Type).Distinct().Order()
        );

    [Fact]
    public void Native_memory_and_libraries_stay_in_platform_namespaces() =>
        Assert.DoesNotContain(Find(Shipped.All, _native), call => !IsPlatform(call));

    /// <summary>
    /// The program has one list of names, which the log and the crash files hide. A connection without an application
    /// around it makes its own.
    /// </summary>
    [Fact]
    public void The_names_to_hide_are_one_list() =>
        Assert.Equal(
            ["QPortico.Core.Ssh.UserNameMask", "QPortico.Launcher.Program"],
            Find(Shipped.All, _names).Select(call => call.Type).Distinct().Order()
        );

    [Fact]
    public void No_code_is_loaded_or_called_by_name() =>
        Assert.Empty(Find(Shipped.All, _dynamicCode));

    /// <summary>
    /// The files of the program are read value by value, so that one damaged entry leaves the others. The serializer also
    /// quotes the file in its messages, and needs generated code in a native build.
    /// </summary>
    [Fact]
    public void JSON_is_read_value_by_value() => Assert.Empty(Find(Shipped.All, _jsonObjects));

    [Theory]
    [InlineData(_files, "Files", "Creates")]
    [InlineData(_openCreations, "Creates")]
    [InlineData(_folderAccess, "FolderAccess")]
    [InlineData(_replaces, "Replaces")]
    [InlineData(_processes, "Starts", "Shell")]
    [InlineData(_shells, "Shell")]
    [InlineData(_certificates, "Certificate")]
    [InlineData(_tls, "Tls", "Certificate")]
    [InlineData(_md5, "Broken")]
    [InlineData(_native, "Native")]
    [InlineData(_dynamicCode, "Dynamic")]
    [InlineData(_jsonObjects, "Json")]
    public void Each_rule_finds_every_sample_that_breaks_it(
        string rule,
        string prefix,
        string? also = null
    )
    {
        var samples = typeof(SecurityRuleSamples)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .ToList();
        var found = Find([typeof(SecurityRuleSamples).Assembly], rule)
            .Where(call => call.Type == typeof(SecurityRuleSamples).FullName)
            .Select(call => call.Method)
            .Distinct()
            .ToLookup(name => name.StartsWith(prefix, StringComparison.Ordinal));

        Assert.Equal(
            samples.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(),
            found[true].Order()
        );
        Assert.All(found[false], name => Assert.StartsWith(also ?? prefix, name));
    }

    private static bool IsPlatform(Call call) =>
        call.Type.StartsWith("QPortico.Core.Util.Os.", StringComparison.Ordinal)
        || call.Type[..call.Type.LastIndexOf('.')].EndsWith(".Platform", StringComparison.Ordinal);

    private static List<Call> Find(IEnumerable<Assembly> assemblies, string forbidden)
    {
        var calls = new List<Call>();
        foreach (var assembly in assemblies)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            calls.AddRange(
                module
                    .GetTypes()
                    // The compiler's own helpers, for example for a list of constants.
                    .Where(type => !Outermost(type).Name.StartsWith('<'))
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method =>
                        method
                            .Body.Instructions.Select(instruction => instruction.Operand)
                            .OfType<MethodReference>()
                            .Select(target => new Call(
                                Outermost(method.DeclaringType).FullName,
                                NameOf(method),
                                Describe(target)
                            ))
                    )
                    .Where(call => Regex.IsMatch(call.Target, forbidden))
            );
        }
        return calls;
    }

    /// <summary>The method in the source: the compiler puts an async body into a type of its own.</summary>
    private static string NameOf(MethodDefinition method)
    {
        var type = method.DeclaringType.Name;
        return method.Name == "MoveNext" && type.StartsWith('<')
            ? type[1..type.IndexOf('>', StringComparison.Ordinal)]
            : method.Name;
    }

    private static string Describe(MethodReference target)
    {
        var parameters = target.Parameters.Select(parameter => parameter.ParameterType.FullName);
        return $"{target.DeclaringType.FullName}::{target.Name}({string.Join(',', parameters)})";
    }

    private static TypeDefinition Outermost(TypeDefinition type) =>
        type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    /// <summary>A call: who makes it, and <c>Namespace.Type::Method(ParameterTypes)</c>.</summary>
    private sealed record Call(string Type, string Method, string Target);
}
