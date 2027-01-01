using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigNoteTests
{
    /// <summary>The keywords of ssh_config(5) of OpenSSH 9.6 as Debian has it, and of 10.6.</summary>
    private static readonly string[] _manual = """
        AddKeysToAgent
        AddressFamily
        BatchMode
        BindAddress
        BindInterface
        CanonicalDomains
        CanonicalizeFallbackLocal
        CanonicalizeHostname
        CanonicalizeMaxDots
        CanonicalizePermittedCNAMEs
        CASignatureAlgorithms
        CertificateFile
        ChannelTimeout
        CheckHostIP
        Ciphers
        ClearAllForwardings
        Compression
        ConnectionAttempts
        ConnectTimeout
        ControlMaster
        ControlPath
        ControlPersist
        DynamicForward
        EnableEscapeCommandline
        EnableSSHKeysign
        EscapeChar
        ExitOnForwardFailure
        FingerprintHash
        ForkAfterAuthentication
        ForwardAgent
        ForwardX11
        ForwardX11Timeout
        ForwardX11Trusted
        GatewayPorts
        GlobalKnownHostsFile
        GSSAPIAuthentication
        GSSAPIClientIdentity
        GSSAPIDelegateCredentials
        GSSAPIKexAlgorithms
        GSSAPIKeyExchange
        GSSAPIRenewalForcesRekey
        GSSAPIServerIdentity
        GSSAPITrustDns
        HashKnownHosts
        HostbasedAcceptedAlgorithms
        HostbasedAuthentication
        HostKeyAlgorithms
        HostKeyAlias
        Hostname
        IdentitiesOnly
        IdentityAgent
        IdentityFile
        IgnoreUnknown
        IPQoS
        KbdInteractiveAuthentication
        KbdInteractiveDevices
        KexAlgorithms
        KnownHostsCommand
        LocalCommand
        LocalForward
        LogLevel
        LogVerbose
        MACs
        NoHostAuthenticationForLocalhost
        NumberOfPasswordPrompts
        ObscureKeystrokeTiming
        PasswordAuthentication
        PermitLocalCommand
        PermitRemoteOpen
        PKCS11Provider
        Port
        PreferredAuthentications
        ProxyCommand
        ProxyJump
        ProxyUseFdpass
        PubkeyAcceptedAlgorithms
        PubkeyAuthentication
        RefuseConnection
        RekeyLimit
        RemoteCommand
        RemoteForward
        RequestTTY
        RequiredRSASize
        RevokedHostKeys
        SecurityKeyProvider
        SendEnv
        ServerAliveCountMax
        ServerAliveInterval
        SessionType
        SetEnv
        StdinNull
        StreamLocalBindMask
        StreamLocalBindUnlink
        StrictHostKeyChecking
        SyslogFacility
        Tag
        TCPKeepAlive
        Tunnel
        TunnelDevice
        UpdateHostKeys
        User
        UserKnownHostsFile
        VerifyHostKeyDNS
        VersionAddendum
        VisualHostKey
        WarnWeakCrypto
        XAuthLocation
        """.ReplaceLineEndings("\n").Split('\n');

    [Theory]
    [InlineData("ForwardAgent yes", true)]
    [InlineData("Ciphers aes256-ctr", true)]
    [InlineData("GSSAPIAuthentication yes", true)]
    [InlineData("PubkeyAcceptedKeyTypes +mock", true)]
    [InlineData("CanonicalizeHostname always", true)]
    [InlineData("MockKeyword 1", true)]
    [InlineData("BatchMode yes", false)]
    [InlineData("AddKeysToAgent yes", false)]
    [InlineData("WarnWeakCrypto no", false)]
    public async Task A_line_without_effect_is_noted(string line, bool forUser)
    {
        var config = await MockConfig.For("x", "", line);

        var note = Assert.Single(config.Notes);
        Assert.Equal((2, forUser), (note.Source.Line, note.ForUser));
        Assert.Null(note.Once);
    }

    [Theory]
    [InlineData("ForwardAgent no")]
    [InlineData("ForwardAgent no\nForwardAgent yes")]
    [InlineData("RekeyLimit default none")]
    [InlineData("SessionType default")]
    [InlineData("Compression yes")]
    [InlineData("LocalCommand mock")]
    [InlineData("UseKeychain yes")]
    [InlineData("Host y\nForwardAgent yes")]
    [InlineData("IgnoreUnknown a,Mock*\nMockKeyword 1")]
    public async Task What_changes_nothing_is_not_noted(string lines) =>
        Assert.Empty((await MockConfig.For("x", lines)).Notes);

    [Theory]
    [InlineData("Match exec \"mock-command\"", ConfigNoteKind.MatchCommand)]
    [InlineData("Match host x !exec \"mock-command\"", ConfigNoteKind.MatchCommand)]
    [InlineData("Match version *", ConfigNoteKind.MatchVersion)]
    [InlineData("Match version * exec a", ConfigNoteKind.MatchCommand)]
    [InlineData("Match exec a version *", ConfigNoteKind.MatchCommand)]
    [InlineData("Match exec a host y", null)]
    [InlineData("Match host y exec a", null)]
    public async Task A_command_in_a_condition_is_noted_when_the_rest_fits(
        string line,
        ConfigNoteKind? expected
    ) =>
        Assert.Equal(
            expected,
            (await MockConfig.For("x", line, "Match final", "Port 1")).Notes.SingleOrDefault()?.Kind
        );

    [Theory]
    [InlineData("IdentityFile ~other/a")]
    [InlineData("IdentityFile a")]
    [InlineData("IdentityFile ${NOT_SET}/a")]
    [InlineData("IdentityFile ~/%C")]
    [InlineData("IdentityFile ~/%l")]
    [InlineData("CertificateFile ~/%C")]
    [InlineData("IdentityAgent ~/%C")]
    [InlineData("IdentityFile ~/${ZERO}")]
    public async Task A_file_that_cannot_be_named_is_noted(string line)
    {
        var config = await MockConfig
            .With(line)
            .ReadAsync(
                MockConfig.Query() with
                {
                    Environment = new Dictionary<string, string> { ["ZERO"] = "\0" },
                }
            );

        Assert.Equal(ConfigNoteKind.Unusable, Assert.Single(config.Notes).Kind);
        Assert.Empty(config.IdentityFiles ?? []);
        Assert.Null(config.IdentityAgent);
    }

    /// <summary>A user name can hold a separator, and must not lead to another folder.</summary>
    [Fact]
    public async Task A_token_in_a_path_is_a_plain_name()
    {
        var config = await MockConfig
            .With("IdentityFile ~/keys/%r")
            .ReadAsync(MockConfig.Query() with { User = "../../mock" });

        Assert.Equal(ConfigNoteKind.Unusable, Assert.Single(config.Notes).Kind);
        Assert.Empty(config.IdentityFiles!);
    }

    [Fact]
    public async Task A_note_of_the_computers_file_is_the_same_until_the_file_changes()
    {
        var one = await Note("Ciphers mock");
        var again = await Note("Ciphers mock");
        var changed = await Note("Ciphers mock\n# new");

        Assert.NotNull(one.Once);
        Assert.Equal(one.Once, again.Once);
        Assert.NotEqual(one.Once, changed.Once);
        Assert.NotEqual(one.Once, (await Note("\nCiphers mock")).Once);
        Assert.True(one.ForUser);
    }

    /// <summary>Several systems turn it on for everyone.</summary>
    /// <summary>The user's file can name the same file; that reading of it has no mark.</summary>
    [Fact]
    public async Task Notes_of_the_computers_files_differ_by_file_line_and_content()
    {
        var folder = Path.GetDirectoryName(MockConfig.SystemFile)!;
        var (one, two) = (Path.Combine(folder, "a"), Path.Combine(folder, "b"));
        async Task<List<string?>> Marks(string text)
        {
            var files = MockConfig.With($"Include {one.Replace('\\', '/')}");
            files.Texts[MockConfig.SystemFile] = "Include a b";
            files.Texts[one] = text;
            files.Texts[two] = text;
            var config = await files.ReadAsync(
                MockConfig.Query() with
                {
                    SystemFile = MockConfig.SystemFile,
                }
            );
            return [.. config.Notes.Where(note => note.Source.IsSystem).Select(note => note.Once)];
        }

        var marks = await Marks("MockKeyword 1\nMockOther 1");
        marks.AddRange(await Marks("MockKeyword 1\nMockOther 2"));

        Assert.DoesNotContain(null, marks);
        Assert.Equal((8, 8), (marks.Count, marks.Distinct().Count()));
    }

    [Fact]
    public async Task Kerberos_in_the_computers_file_is_only_logged() =>
        Assert.False((await Note("GSSAPIAuthentication yes")).ForUser);

    [Fact]
    public async Task Notes_are_bounded_and_counted()
    {
        var lines = Enumerable.Range(0, ConfigReader.MostNotes + 3).Select(i => $"Mock{i} 1");

        var config = await MockConfig.For("x", [.. lines]);

        Assert.Equal((ConfigReader.MostNotes, 3), (config.Notes.Count, config.MoreNotes));
    }

    /// <summary>
    /// <c>ssh</c> could go another way because of these lines: a wrong "false" sends a password to the wrong host.
    /// </summary>
    [Theory]
    [InlineData("Match exec mock", true)]
    [InlineData("Match version *", true)]
    [InlineData("ProxyJmp gate", true)]
    [InlineData("CanonicalizeHostname yes", true)]
    [InlineData("canonicalizehostname ALWAYS", true)]
    [InlineData("Ciphers aes256-ctr", false)]
    [InlineData("KnownHostsCommand /mock", false)]
    [InlineData("BindInterface mock0", false)]
    [InlineData("PermitLocalCommand yes", false)]
    [InlineData("BatchMode yes", false)]
    [InlineData("IdentityFile ~other/a", false)]
    [InlineData("LocalForward 1 /mock/socket", false)]
    [InlineData("SendEnv *", false)]
    public async Task A_line_that_can_change_the_route_is_marked(string line, bool expected) =>
        Assert.Equal(
            expected,
            Assert.Single((await MockConfig.For("x", line)).Notes).MayChangeRoute
        );

    /// <summary>A keyword that gets a note one day has to be looked at.</summary>
    [Fact]
    public async Task Of_the_known_keywords_one_changes_the_route()
    {
        List<string> marked = [];
        foreach (
            var keyword in _manual.Where(name =>
                ConfigKeywords.Find(name)!.Use is ConfigUse.Note or ConfigUse.Log
            )
        )
        {
            var config = await MockConfig.For("x", $"{keyword} mock");
            marked.AddRange(
                config.Notes.Where(note => note.MayChangeRoute).Select(note => note.Keyword)
            );
        }

        Assert.Equal(["CanonicalizeHostname"], marked);
    }

    [Fact]
    public async Task Notes_about_the_route_have_their_own_count()
    {
        var config = await MockConfig.For(
            "x",
            [.. Enumerable.Range(0, ConfigReader.MostNotes + 3).Select(i => $"Mock{i} 1")]
        );

        Assert.Equal((3, 3), (config.MoreNotes, config.MoreRouteNotes));
    }

    [Fact]
    public async Task The_stamp_changes_with_every_file()
    {
        async Task<string> Stamp(string user, string included, string? name = null)
        {
            var files = MockConfig.With(user, "Host other", "Include a*");
            var folder = Path.GetDirectoryName(MockConfig.UserFile)!;
            files.Texts[Path.Combine(folder, name ?? "a1")] = included;
            return (await files.ReadAsync(MockConfig.Query())).Stamp;
        }

        var one = await Stamp("# 1", "# a");

        Assert.Equal(one, await Stamp("# 1", "# a"));
        Assert.NotEqual(one, await Stamp("# 2", "# a"));
        Assert.NotEqual(one, await Stamp("# 1", "# b"));
        Assert.NotEqual(one, await Stamp("# 1", "# a", "a2"));
    }

    /// <summary>None may count as unknown.</summary>
    [Fact]
    public void Every_keyword_of_the_manual_page_is_known()
    {
        Assert.All(_manual, name => Assert.Equal(name, ConfigKeywords.Find(name)?.Name));
    }

    [Fact]
    public async Task An_unknown_keyword_is_cleaned_and_cut()
    {
        var config = await MockConfig.For("x", "\u202Eevil" + new string('a', 100) + " 1");

        Assert.Equal("_evil" + new string('a', 35), Assert.Single(config.Notes).Keyword);
    }

    private static async Task<ConfigNote> Note(string text)
    {
        var files = new MockConfig { Texts = { [MockConfig.SystemFile] = text } };
        var config = await files.ReadAsync(
            MockConfig.Query() with
            {
                SystemFile = MockConfig.SystemFile,
            }
        );
        return Assert.Single(config.Notes);
    }
}
