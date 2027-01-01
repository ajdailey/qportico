using System.Net.Sockets;

namespace QPortico.Core.Ssh.Config;

/// <summary>Turns the lines that count into settings.</summary>
internal sealed class ConfigValues
{
    private readonly ConfigQuery _query;
    private readonly ConfigReader _reader;
    private readonly string _host;
    private readonly string? _user;
    private readonly int? _port;
    private readonly string? _alias;
    private readonly ConfigTokens _tokens;

    internal ConfigValues(ConfigQuery query, ConfigReader reader)
    {
        _query = query;
        _reader = reader;
        _host = reader.First("Hostname") is { } host ? Host(host, query) : query.Host;
        _port = Port(reader.First("Port"));
        var port = query.Port ?? _port ?? SshTarget.DefaultPort;
        var before = new ConfigTokens(query, _host, "", port);
        _user = reader.First("User") is { } user
            ? Filled(user, user.Word(), before, ConfigTokens.OfUser)
            : null;
        query.LogMask?.AddUser(_user ?? "");
        if (_user is not null && !HostName.IsUser(_user))
        {
            throw reader.First("User")!.Damaged("it is no user name");
        }
        _alias = reader.First("HostKeyAlias")?.Word();
        if (_alias is not null && !HostName.IsHost(_alias))
        {
            throw reader.First("HostKeyAlias")!.Damaged("it is no host name");
        }
        _tokens = new ConfigTokens(
            query,
            _host,
            query.User ?? _user ?? query.LocalUser,
            port,
            _alias ?? "",
            reader.First("ProxyJump")?.Value ?? ""
        );
    }

    /// <summary>Returns the host to connect to, in lower case as OpenSSH has it.</summary>
    /// <param name="entry">A line with <c>Hostname</c>.</param>
    /// <param name="query">The typed host.</param>
    /// <exception cref="ConfigException">It is no host.</exception>
    internal static string Host(ConfigEntry entry, ConfigQuery query)
    {
        var tokens = new ConfigTokens(query, query.Host, "", 0);
        var host = Filled(entry, entry.Word(), tokens, ConfigTokens.OfHost, variables: false);
        return HostName.IsHost(host) ? Lower(host) : throw entry.Damaged("it is no host name");
    }

    /// <summary>
    /// Changes the ASCII letters of a host to lower case. Another letter stays: U+212A would become a
    /// <c>k</c>.
    /// </summary>
    internal static string Lower(string host) =>
        string.Concat(host.Select(each => char.IsAscii(each) ? char.ToLowerInvariant(each) : each));

    /// <summary>Returns the port of a line; null without one.</summary>
    /// <exception cref="ConfigException">It is no port.</exception>
    internal static int? Port(ConfigEntry? entry) =>
        entry is null
            ? null
            : ConfigNumbers.Port(entry.Word()) ?? throw entry.Damaged("it is no port");

    /// <summary>Reads every setting.</summary>
    /// <exception cref="ConfigException">A value is damaged.</exception>
    internal HostConfig Build()
    {
        AddNotes();
        var routes = new ConfigRoutes(_reader, _tokens);
        return new HostConfig(_host)
        {
            User = _user,
            UserSource = _reader.First("User")?.Source,
            Port = _port,
            PortSource = _reader.First("Port")?.Source,
            AddressFamily = Family(),
            ConnectTimeout = Time("ConnectTimeout") is { Ticks: > 0 } time ? time : null,
            KeepAlive = Time("ServerAliveInterval"),
            KeepAliveSource = _reader.First("ServerAliveInterval")?.Source,
            HostKeyAlias = _alias,
            UserKnownHosts = KnownHosts("UserKnownHostsFile"),
            GlobalKnownHosts = KnownHosts("GlobalKnownHostsFile"),
            KnownHostsOnly = KnownHostsOnly(),
            RevokedHostKeys = Revoked(),
            HashKnownHosts = Switch("HashKnownHosts"),
            IdentityFiles = _reader.Entries.ContainsKey("IdentityFile")
                ? Files("IdentityFile")
                : null,
            CertificateFiles = Files("CertificateFile"),
            IdentitiesOnly = Switch("IdentitiesOnly"),
            IdentityAgent = Agent(),
            PreferredAuthentications = _reader
                .First("PreferredAuthentications")
                ?.Word()
                .Split(',', StringSplitOptions.RemoveEmptyEntries),
            KeyLogin = KeyLogin(),
            PasswordLogin = Switch("PasswordAuthentication"),
            InteractiveLogin = Switch("KbdInteractiveAuthentication"),
            StatesRoute = routes.IsStated,
            Jumps = routes.Jumps(),
            ProxyCommand = routes.Command(),
            Forwards = routes.Forwards(),
            RemoteCommand =
                _reader.First("RemoteCommand") is { } remote && !remote.IsNone()
                    ? Value(Filled(remote, remote.Line(), _tokens, ConfigTokens.OfMost), remote)
                    : null,
            Variables = new ConfigVariables(_query, _reader, _tokens).Read(),
            Refusal = _reader.First("RefuseConnection") is { } refusal
                ? Value(string.Join(' ', refusal.Words()), refusal)
                : null,
            Notes = _reader.Notes,
            MoreNotes = _reader.MoreNotes,
            MoreRouteNotes = _reader.MoreRouteNotes,
            Stamp = _reader.Stamp(),
        };
    }

    /// <summary>Fills in the tokens of a value that nothing can be done without.</summary>
    /// <exception cref="ConfigException">It is damaged or needs something that is not there.</exception>
    internal static string Filled(
        ConfigEntry entry,
        string text,
        ConfigTokens tokens,
        string allowed,
        bool variables = true
    ) =>
        tokens.Expand(text, allowed, variables, out var result) == ConfigExpansion.Done
            ? result
            : throw entry.Damaged("a token or variable cannot be filled in");

    private void AddNotes()
    {
        foreach (var entry in _reader.Order)
        {
            var use = entry.Keyword.Use;
            if (
                use is ConfigUse.Note or ConfigUse.Log
                && !entry.Keyword.Harmless.Contains(
                    string.Join(' ', ConfigText.Words(entry.Value) ?? []),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            {
                // Some systems turn Kerberos on for everyone, so this line there tells the user nothing.
                var isUsual =
                    entry.Source.IsSystem
                    && entry.Keyword.Name == ConfigKeywords.GssapiAuthentication;
                Note(entry, ConfigNoteKind.NotUsed, use == ConfigUse.Note && !isUsual);
            }
        }
    }

    private void Note(ConfigEntry entry, ConfigNoteKind kind, bool forUser = true) =>
        _reader.Add(entry.Note(kind, forUser));

    private AddressFamily? Family() =>
        _reader.First("AddressFamily") is not { } entry
            ? null
            : entry.Word().ToUpperInvariant() switch
            {
                "ANY" => null,
                "INET" => System.Net.Sockets.AddressFamily.InterNetwork,
                "INET6" => System.Net.Sockets.AddressFamily.InterNetworkV6,
                _ => throw entry.Damaged("it is no address family"),
            };

    private TimeSpan? Time(string keyword)
    {
        if (_reader.First(keyword) is not { } entry)
        {
            return null;
        }
        return entry.IsNone()
            ? TimeSpan.Zero
            : ConfigNumbers.Time(entry.Word()) ?? throw entry.Damaged("it is no time");
    }

    private bool? Switch(string keyword) => _reader.First(keyword)?.IsOn();

    private bool? KeyLogin() =>
        _reader.First("PubkeyAuthentication") is not { } entry ? null
        : entry.Word().ToUpperInvariant() is "UNBOUND" or "HOST-BOUND" ? true
        : entry.IsOn();

    /// <summary>Every value but "yes" ends in the usual question, which the other values wanted to avoid.</summary>
    private bool? KnownHostsOnly()
    {
        if (_reader.First("StrictHostKeyChecking") is not { } entry)
        {
            return null;
        }
        switch (entry.Word().ToUpperInvariant())
        {
            case "ASK":
                return false;
            case "OFF" or "ACCEPT-NEW":
                Note(entry, ConfigNoteKind.NotUsed, forUser: false);
                return false;
            default:
                var isOn = entry.IsOn();
                if (!isOn)
                {
                    Note(entry, ConfigNoteKind.NotUsed, forUser: false);
                }
                return isOn;
        }
    }

    /// <summary>One file that cannot be named ends the attempt: it could say that a key is revoked.</summary>
    private ConfigValue<IReadOnlyList<string>>? KnownHosts(string keyword)
    {
        if (_reader.First(keyword) is not { } entry)
        {
            return null;
        }
        var words = entry.Words();
        if (words.Any(ConfigEntry.IsNoneWord))
        {
            return words.Count == 1
                ? new([], entry.Source)
                : throw entry.Damaged("\"none\" stands beside other files");
        }
        return new([.. words.Select(word => Required(entry, word))], entry.Source);
    }

    private ConfigValue<string>? Revoked() =>
        _reader.First("RevokedHostKeys") is { } entry && !entry.IsNone()
            ? Value(Required(entry, entry.Word()), entry)
            : null;

    private string Required(ConfigEntry entry, string word) =>
        _tokens.ExpandPath(word, null, out var path) == ConfigExpansion.Done
            ? path
            : throw entry.Damaged("a path is no full one or cannot be filled in");

    /// <summary>A file that cannot be named is left out with a note, as a missing key file is.</summary>
    private List<ConfigValue<string>> Files(string keyword)
    {
        List<ConfigValue<string>> files = [];
        foreach (var entry in _reader.Entries.GetValueOrDefault(keyword, []))
        {
            var word = entry.Word();
            if (ConfigEntry.IsNoneWord(word))
            {
                continue;
            }
            switch (_tokens.ExpandPath(word, null, out var path))
            {
                case ConfigExpansion.Damaged:
                    throw entry.Damaged("a token or variable is not written correctly");
                case ConfigExpansion.Unusable:
                    Note(entry, ConfigNoteKind.Unusable);
                    break;
                default:
                    if (files.TrueForAll(file => file.Value != path))
                    {
                        files.Add(new(path, entry.Source));
                    }
                    break;
            }
        }
        return files;
    }

    /// <summary>
    /// A name of a variable stands for its value, with and without <c>$</c>. When it has none, the note says
    /// so and the usual agent is asked.
    /// </summary>
    private ConfigValue<string>? Agent()
    {
        if (_reader.First("IdentityAgent") is not { } entry)
        {
            return null;
        }
        var word = entry.Word();
        if (ConfigEntry.IsNoneWord(word))
        {
            return Value("", entry);
        }
        var variable =
            word == "SSH_AUTH_SOCK" ? word
            : word.StartsWith('$') && !word.StartsWith("${", StringComparison.Ordinal) ? word[1..]
            : null;
        if (variable is not null)
        {
            word = _query.Environment.GetValueOrDefault(variable, "");
        }
        else if (word.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase))
        {
            return Value(word, entry);
        }
        else
        {
            var expansion = _tokens.ExpandPath(word, null, out word);
            if (expansion == ConfigExpansion.Damaged)
            {
                throw entry.Damaged("a token or variable is not written correctly");
            }
        }
        if (word.Length > 0)
        {
            return Value(word, entry);
        }
        Note(entry, ConfigNoteKind.Unusable);
        return null;
    }

    private static ConfigValue<string> Value(string text, ConfigEntry entry) =>
        new(text, entry.Source);
}
