namespace QPortico.Core.Ssh.Config;

/// <summary>Reads how to reach the host, and its tunnels.</summary>
/// <param name="reader">Has the lines.</param>
/// <param name="tokens">Fills in jump hosts.</param>
internal sealed class ConfigRoutes(ConfigReader reader, ConfigTokens tokens)
{
    private readonly ConfigEntry? _route = Route(reader);

    /// <summary>Whether a line decides how to reach the host, also when it says directly.</summary>
    internal bool IsStated => _route is not null;

    /// <summary>The jump hosts; null for none.</summary>
    internal ConfigValue<IReadOnlyList<string>>? Jumps()
    {
        if (_route is not { Keyword.Name: "ProxyJump" } entry || entry.IsNone())
        {
            return null;
        }
        // First the split: a comma in the user name must not add a host.
        string[] hosts =
        [
            .. entry
                .Word()
                .Split(',')
                .Select(host =>
                    ConfigValues.Filled(entry, host, tokens, ConfigTokens.OfProxy, variables: false)
                ),
        ];
        return hosts.Any(host => host.Length == 0 || ConfigEntry.IsNoneWord(host))
            ? throw entry.Damaged("a jump host is missing")
            : new(hosts, entry.Source);
    }

    /// <summary>The command, with its tokens, since the user allows it as it is written.</summary>
    internal ConfigValue<string>? Command() =>
        _route is not { Keyword.Name: "ProxyCommand" } entry || entry.IsNone() ? null
        : reader.First("ProxyUseFdpass")?.IsOn() == true
            ? throw entry.Damaged("it does not work together with ProxyUseFdpass")
        : new(entry.Line(), entry.Source);

    /// <summary>The tunnels, in their order.</summary>
    internal List<ConfigValue<ConfigForward>> Forwards()
    {
        List<ConfigValue<ConfigForward>> all = [];
        if (reader.First("ClearAllForwardings")?.IsOn() == true)
        {
            return all;
        }
        foreach (var entry in reader.Order)
        {
            ConfigForwardKind? named = entry.Keyword.Name switch
            {
                "LocalForward" => ConfigForwardKind.Local,
                "RemoteForward" => ConfigForwardKind.Remote,
                "DynamicForward" => ConfigForwardKind.Dynamic,
                _ => null,
            };
            if (named is not { } kind)
            {
                continue;
            }
            var words = entry.Words();
            if (ConfigForward.Parse(kind, words) is { } forward)
            {
                // A second one like it could only fail, so it counts once, as in OpenSSH.
                if (all.TrueForAll(each => each.Value != forward))
                {
                    all.Add(new(forward, entry.Source));
                }
            }
            else if (ConfigForward.IsOther(kind, words))
            {
                reader.Add(entry.Note(ConfigNoteKind.Unusable));
            }
            else
            {
                throw entry.Damaged("it is no tunnel");
            }
        }
        return all;
    }

    /// <summary>
    /// The line that decides how to reach the host. <c>ProxyCommand none</c> stops a later
    /// <c>ProxyJump</c>, but not the other way round.
    /// </summary>
    private static ConfigEntry? Route(ConfigReader reader)
    {
        var command = reader.First("ProxyCommand");
        var jump = reader.First("ProxyJump");
        if (command is null || jump is null)
        {
            return command ?? jump;
        }
        return reader.Order.IndexOf(command) < reader.Order.IndexOf(jump) || jump.IsNone()
            ? command
            : jump;
    }
}
