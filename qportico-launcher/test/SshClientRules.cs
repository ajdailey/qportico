using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> for the SSH client and its parts. They read the
/// compiled code, where every use of a type, a member or a text shows.
/// </summary>
public sealed class SshClientRules : IDisposable
{
    private const string _client = "QPortico.Ssh.Client";

    private const string _transport = $"{_client}.Transport";

    private const string _tunnels = $"{_client}.Tunnels";

    private const string _forwarding = $"{_client}.Forwarding";

    private const string _random = "System.Random";

    /// <summary>Accepted only from a host the user has allowed them for.</summary>
    private static readonly string[] _weakNames =
    [
        "diffie-hellman-group14-sha1",
        "diffie-hellman-group1-sha1",
        "ssh-rsa",
        "aes256-cbc",
        "aes128-cbc",
        "3des-cbc",
        "hmac-sha1",
    ];

    private readonly ModuleDefinition _module = ModuleDefinition.ReadModule(
        typeof(Ssh.SshConnector).Assembly.Location
    );

    public void Dispose() => _module.Dispose();

    /// <summary>Another SSH library, or any other package, would be one that nobody has decided on.</summary>
    [Fact]
    public void The_module_uses_only_the_system_BouncyCastle_and_the_contract()
    {
        Check(_module.GetTypes(), IsForeign);
        Assert.DoesNotContain(_module.AssemblyReferences, each => IsForeign(each.Name + "."));
    }

    /// <summary>The same search finds each sample that breaks the rule.</summary>
    [Fact]
    public void A_foreign_library_is_found_wherever_it_is_used()
    {
        using var tests = ModuleDefinition.ReadModule(GetType().Assembly.Location);
        var samples = tests.GetTypes().Single(type => type.Name == nameof(SshClientRuleSamples));

        var found = samples
            .NestedTypes.Where(type => IsUsing(type))
            .Select(type => type.Name)
            .Order();

        Assert.Equal(
            samples
                .NestedTypes.Select(type => type.Name)
                .Where(name => name.StartsWith("Foreign", StringComparison.Ordinal))
                .Order(),
            found
        );
        Assert.Equal(5, found.Count());

        static bool IsUsing(TypeDefinition type) =>
            Uses(type)
                .SelectMany(Parts)
                .Any(part =>
                    IsForeign(part.FullName) && !Matches(part.FullName, "QPortico.Launcher")
                ) || type.NestedTypes.Any(IsUsing);
    }

    /// <summary>Whether a type is of a library that the module may not use. A type without a namespace is its own.</summary>
    private static bool IsForeign(string used) =>
        used.Contains('.')
        && !Matches(used, "System")
        && !Matches(used, "Microsoft.Win32")
        && !Matches(used, "Microsoft.Extensions.Logging")
        && !Matches(used, "BouncyCastle.Cryptography")
        && !Matches(used, "Org.BouncyCastle")
        && !Matches(used, "QPortico.Core")
        && !Matches(used, "QPortico.Ssh");

    [Fact]
    public void BouncyCastle_is_used_only_for_cryptography_and_key_files() =>
        Check(
            Within(_client).Except(Within($"{_client}.Crypto")).Except(Within($"{_client}.Keys")),
            used => Matches(used, "Org.BouncyCastle")
        );

    [Fact]
    public void Cryptography_of_the_system_is_used_only_where_keys_are() =>
        Check(
            Within(_client)
                .Except(Within($"{_client}.Crypto"))
                .Except(Within($"{_client}.Keys"))
                .Except(Within($"{_client}.HostKeys")),
            used => Matches(used, "System.Security.Cryptography")
        );

    [Fact]
    public void The_encoding_uses_nothing_else_of_the_client() =>
        Check(Within($"{_client}.Wire"), used =>
            Matches(used, _client) && !Matches(used, $"{_client}.Wire")
        );

    [Fact]
    public void The_cryptography_uses_only_the_encoding() =>
        Check(Within($"{_client}.Crypto"), used =>
            Matches(used, _client)
            && !Matches(used, $"{_client}.Crypto")
            && !Matches(used, $"{_client}.Wire")
        );

    [Fact]
    public void The_transport_uses_only_the_encoding_and_the_cryptography() =>
        Check(Within(_transport), used =>
            Matches(used, _client)
            && !Matches(used, _transport)
            && !Matches(used, $"{_client}.Crypto")
            && !Matches(used, $"{_client}.Wire")
        );

    /// <summary>What a proxy is asked and answers. The login decides about questions and connections.</summary>
    [Fact]
    public void The_proxies_use_only_the_encoding_and_the_cryptography() =>
        Check(Within($"{_client}.Proxy"), used =>
            (Matches(used, "System.Net.Sockets") && used != "System.Net.Sockets.AddressFamily")
            || used == "QPortico.Core.Ssh.ISshQuestions"
            || (
                Matches(used, _client)
                && !Matches(used, $"{_client}.Proxy")
                && !Matches(used, $"{_client}.Crypto")
                && !Matches(used, $"{_client}.Wire")
            )
        );

    /// <summary>
    /// The connection can be a proxy's, a program's or another host's: everything after the dialer
    /// gets a stream.
    /// </summary>
    [Fact]
    public void Only_the_dialer_knows_of_sockets()
    {
        const string sockets = "System.Net.Sockets";
        var dialer = Within(_transport)
            .Where(type => Outermost(type).FullName == $"{_transport}.Dialer")
            .ToList();
        Check(Within(_transport).Except(dialer), used => Matches(used, sockets));
        // The same search finds them where they belong.
        Assert.Contains(dialer.SelectMany(Uses), used => Matches(used.FullName, sockets));
    }

    /// <summary>They join two streams, and know no channel.</summary>
    [Fact]
    public void The_tunnels_use_only_the_log_and_the_text_of_the_client() =>
        Check(Within(_tunnels), used =>
            Matches(used, _client)
            && !Matches(used, _tunnels)
            && used != $"{_transport}.IClientLog"
            && used != $"{_client}.Files.ShownText"
        );

    /// <summary>A channel is the host's side of a tunnel, never the computer's.</summary>
    [Fact]
    public void The_channels_know_of_no_sockets() =>
        Check(Within($"{_client}.Channels"), used => Matches(used, "System.Net.Sockets"));

    /// <summary>It decides on bytes. Which channel they come from is not its concern.</summary>
    [Fact]
    public void Agent_forwarding_knows_of_no_channels_and_no_sockets() =>
        Check(Within(_forwarding), used =>
            Matches(used, $"{_client}.Channels") || Matches(used, "System.Net.Sockets")
        );

    /// <summary>A stream to an agent elsewhere could be joined to a channel, past every question.</summary>
    [Fact]
    public void Only_the_agents_client_opens_an_agent_and_only_two_parts_use_that()
    {
        const string client = $"{_client}.Agent.AgentClient";
        const string open = "IAgentEndpoint::OpenAsync$";
        var keys = Within(_forwarding)
            .Where(type => Outermost(type).FullName == $"{_forwarding}.ForwardedKeys")
            .ToList();
        CheckCalls(Within(_client).Except(Within($"{_client}.Agent")), open);
        Check(
            Within(_client)
                .Except(Within($"{_client}.Agent"))
                .Except(Within($"{_client}.Login"))
                .Except(keys),
            used => used == client
        );
        // The same searches find both where they belong.
        Assert.Contains(keys.SelectMany(Uses), used => used.FullName == client);
        Assert.Contains(Within($"{_client}.Agent").SelectMany(Calls), call =>
            Regex.IsMatch(call, open)
        );
    }

    [Fact]
    public void Weak_algorithms_are_named_only_where_they_are_offered_and_made()
    {
        var named = Within(_client)
            .Except(Within($"{_client}.Crypto"))
            .Where(type => Outermost(type).FullName != $"{_client}.Transport.Offers")
            .SelectMany(type => Texts(type).Select(text => (type, text)))
            .Where(pair => _weakNames.Any(pair.text.Contains))
            .Select(pair => $"{pair.type.FullName} names {pair.text}");

        Assert.Empty(named);
        // The same search finds the name of the RSA key type where it belongs.
        Assert.Contains(Within($"{_client}.Crypto").SelectMany(Texts), text => text == "ssh-rsa");
    }

    [Fact]
    public void Platform_code_of_the_client_is_in_the_agents_platform_namespace()
    {
        const string platform = $"{_client}.Agent.Platform";
        Check(Within(_client).Except(Within(platform)), used =>
            Matches(used, "System.IO.Pipes")
            || used
                is "System.Net.Sockets.UnixDomainSocketEndPoint"
                    or "System.Runtime.Versioning.SupportedOSPlatformAttribute"
                    or "System.Runtime.InteropServices.Marshal"
        );
        var named = Within(_client)
            .Where(type => type.Namespace.EndsWith(".Platform", StringComparison.Ordinal))
            .Where(type => type.Namespace != platform);
        Assert.Empty(named);
    }

    /// <summary>
    /// Any other mechanism than Kerberos would send an answer made from the user's password, and
    /// <c>Negotiate</c> falls back to one.
    /// </summary>
    [Fact]
    public void Only_one_class_uses_the_systems_login_and_it_names_only_Kerberos()
    {
        const string library = "System.Net.Security.NegotiateAuthentication";
        const string user = $"{_client}.Kerberos.SystemKerberos";
        var system = Within(_client).Where(type => Outermost(type).FullName == user).ToList();
        Check(Within(_client).Except(system), used =>
            used.StartsWith(library, StringComparison.Ordinal)
        );
        // The same searches find both where they belong.
        Assert.Contains(system.SelectMany(Uses), used => used.FullName == library);
        Assert.Contains(system.SelectMany(Texts), text => text == "Kerberos");
        Assert.DoesNotContain(system.SelectMany(Texts), text => text is "Negotiate" or "NTLM");
    }

    /// <summary>A comparison that stops at the first difference tells how much of a tag is right.</summary>
    [Fact]
    public void Secret_bytes_are_never_compared_by_a_call_that_stops_early() =>
        CheckCalls(Within($"{_client}.Crypto"), "::(SequenceEqual|SequenceCompareTo|StartsWith)$");

    [Fact]
    public void Random_numbers_come_from_the_system() =>
        Check(Within(_client), used => used == _random);

    /// <summary>The types of a namespace and those below it, with what the compiler made of them.</summary>
    private IEnumerable<TypeDefinition> Within(string name) =>
        _module.GetTypes().Where(type => Matches(Outermost(type).FullName, name));

    private static bool Matches(string type, string name) =>
        type.StartsWith(name + ".", StringComparison.Ordinal);

    private static TypeDefinition Outermost(TypeDefinition type) =>
        type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    private static void Check(IEnumerable<TypeDefinition> types, Func<string, bool> forbidden)
    {
        var checkedTypes = types.ToList();
        // A renamed namespace must not turn the rule off.
        Assert.NotEmpty(checkedTypes);
        var used = checkedTypes.SelectMany(type =>
            Uses(type)
                .SelectMany(Parts)
                .Select(part => part.FullName)
                .Where(forbidden)
                .Distinct()
                .Select(name => $"{type.FullName} uses {name}")
        );
        Assert.Empty(used);
    }

    private static void CheckCalls(IEnumerable<TypeDefinition> types, string forbidden)
    {
        var checkedTypes = types.ToList();
        Assert.NotEmpty(checkedTypes);
        var calls = checkedTypes.SelectMany(Calls).Where(call => Regex.IsMatch(call, forbidden));
        Assert.Empty(calls);
    }

    private static IEnumerable<string> Calls(TypeDefinition type) =>
        Instructions(type)
            .Select(instruction => instruction.Operand)
            .OfType<MethodReference>()
            .Select(call => $"{call.DeclaringType.FullName}::{call.Name}");

    private static IEnumerable<Instruction> Instructions(TypeDefinition type) =>
        type.Methods.Where(method => method.HasBody).SelectMany(method => method.Body.Instructions);

    /// <summary>Every type a type names in its members, their code and their attributes.</summary>
    private static IEnumerable<TypeReference> Uses(TypeDefinition type)
    {
        var bodies = type.Methods.Where(method => method.HasBody).Select(method => method.Body);
        var attributes = type
            .CustomAttributes.Concat(type.Methods.SelectMany(method => method.CustomAttributes))
            .Concat(type.Fields.SelectMany(field => field.CustomAttributes))
            .Concat(type.Properties.SelectMany(property => property.CustomAttributes));
        return new[] { type.BaseType }
            .Concat(type.Interfaces.Select(each => each.InterfaceType))
            .Concat(type.Fields.Select(field => field.FieldType))
            .Concat(type.Methods.SelectMany(Signature))
            .Concat(attributes.Select(attribute => attribute.AttributeType))
            .Concat(bodies.SelectMany(body => body.Variables).Select(local => local.VariableType))
            .Concat(
                bodies
                    .SelectMany(body => body.ExceptionHandlers)
                    .Select(handler => handler.CatchType)
            )
            .Concat(Instructions(type).SelectMany(instruction => Named(instruction.Operand)))
            .OfType<TypeReference>();
    }

    private static IEnumerable<TypeReference> Named(object? operand) =>
        operand switch
        {
            TypeReference type => [type],
            FieldReference field => [field.DeclaringType, field.FieldType],
            GenericInstanceMethod method =>
            [
                method.DeclaringType,
                .. Signature(method),
                .. method.GenericArguments,
            ],
            MethodReference method => [method.DeclaringType, .. Signature(method)],
            _ => [],
        };

    private static IEnumerable<TypeReference> Signature(MethodReference method) =>
        method.Parameters.Select(parameter => parameter.ParameterType).Append(method.ReturnType);

    /// <summary>A type with its element, its type arguments and the types it is nested in.</summary>
    private static IEnumerable<TypeReference> Parts(TypeReference type) =>
        type switch
        {
            GenericInstanceType generic =>
            [
                .. Parts(generic.ElementType),
                .. generic.GenericArguments.SelectMany(Parts),
            ],
            TypeSpecification other => Parts(other.ElementType),
            { DeclaringType: { } outer } => [type, .. Parts(outer)],
            _ => [type],
        };

    /// <summary>
    /// Every text in a type's code: strings, constants, and the bytes of <c>""u8</c> literals, which
    /// the compiler keeps in fields of its own.
    /// </summary>
    private static IEnumerable<string> Texts(TypeDefinition type)
    {
        foreach (var constant in type.Fields.Select(field => field.Constant).OfType<string>())
        {
            yield return constant;
        }
        foreach (var operand in Instructions(type).Select(instruction => instruction.Operand))
        {
            if (operand is string text)
            {
                yield return text;
            }
            else if (operand is FieldReference field && field.Resolve() is { } data)
            {
                yield return Encoding.UTF8.GetString(data.InitialValue ?? []).TrimEnd('\0');
            }
        }
    }
}
