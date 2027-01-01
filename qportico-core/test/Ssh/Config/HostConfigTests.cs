using System.Net.Sockets;
using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class HostConfigTests
{
    private static string In(params string[] names) => Path.Combine([MockConfig.Home, .. names]);

    [Fact]
    public async Task Without_a_file_nothing_is_stated()
    {
        var config = await new MockConfig().ReadAsync(MockConfig.Query());

        Assert.Equal("x", config.Host);
        Assert.Null(config.User);
        Assert.Null(config.Port);
        Assert.Null(config.IdentityFiles);
        Assert.Null(config.UserKnownHosts);
        Assert.False(config.StatesRoute);
        Assert.Empty(config.Notes);
    }

    [Fact]
    public async Task The_first_value_wins_and_key_files_add_up()
    {
        var config = await MockConfig.For(
            "x",
            "Host x",
            "User one",
            "IdentityFile ~/a",
            "IdentityFile ~/a",
            "Host *",
            "User two",
            "Port 2222",
            "IdentityFile ~/b",
            "SetEnv A=1 A=2",
            "SetEnv B=2"
        );

        Assert.Equal("one", config.User);
        Assert.Equal(2222, config.Port);
        Assert.Equal([In("a"), In("b")], config.IdentityFiles!.Select(file => file.Value));
        Assert.Equal(["A=1"], config.Variables.Select(each => $"{each.Name}={each.Value}"));
    }

    [Fact]
    public async Task The_computers_file_counts_after_the_users()
    {
        var files = MockConfig.With("Host x", "User mine");
        files.Texts[MockConfig.SystemFile] = "User theirs\nPort 23";

        var config = await files.ReadAsync(
            MockConfig.Query() with
            {
                SystemFile = MockConfig.SystemFile,
            }
        );

        Assert.Equal(("mine", 23), (config.User, config.Port));
    }

    [Theory]
    [InlineData("AddressFamily inet", AddressFamily.InterNetwork)]
    [InlineData("AddressFamily INET6", AddressFamily.InterNetworkV6)]
    [InlineData("AddressFamily any", null)]
    public async Task Address_family(string line, AddressFamily? expected) =>
        Assert.Equal(expected, (await MockConfig.For("x", line)).AddressFamily);

    [Theory]
    [InlineData("90", 90)]
    [InlineData("1m30", 90)]
    [InlineData("1H2", 3602)]
    [InlineData("none", null)]
    [InlineData("0", null)]
    [InlineData("99999999999999999999w", 31_536_000)]
    public async Task Connect_timeout(string time, int? seconds) =>
        Assert.Equal(
            seconds,
            (int?)(await MockConfig.For("x", "ConnectTimeout " + time)).ConnectTimeout?.TotalSeconds
        );

    [Fact]
    public async Task Keep_alive_can_be_turned_off()
    {
        Assert.Equal(TimeSpan.Zero, (await MockConfig.For("x", "ServerAliveInterval 0")).KeepAlive);
        Assert.Null((await MockConfig.For("x")).KeepAlive);
    }

    [Theory]
    [InlineData("yes", true, 0)]
    [InlineData("ask", false, 0)]
    [InlineData("no", false, 1)]
    [InlineData("OFF", false, 1)]
    [InlineData("accept-new", false, 1)]
    public async Task Only_a_strict_check_of_host_keys_is_used(
        string value,
        bool expected,
        int notes
    )
    {
        var config = await MockConfig.For("x", "StrictHostKeyChecking " + value);

        Assert.Equal(expected, config.KnownHostsOnly);
        Assert.Equal(notes, config.Notes.Count);
        Assert.DoesNotContain(config.Notes, note => note.ForUser);
    }

    [Fact]
    public async Task Host_key_settings()
    {
        var config = await MockConfig.For(
            "x",
            "HostKeyAlias other",
            "UserKnownHostsFile ~/%k ~/.ssh/two",
            "GlobalKnownHostsFile none",
            "RevokedHostKeys ~/revoked",
            "HashKnownHosts yes"
        );

        Assert.Equal("other", config.HostKeyAlias);
        Assert.Equal([In("other"), In(".ssh", "two")], config.UserKnownHosts!.Value);
        Assert.Empty(config.GlobalKnownHosts!.Value);
        Assert.Equal(In("revoked"), config.RevokedHostKeys!.Value);
        Assert.True(config.HashKnownHosts);
    }

    [Fact]
    public async Task Ways_to_log_in()
    {
        var config = await MockConfig.For(
            "x",
            "PreferredAuthentications password,publickey",
            "PubkeyAuthentication host-bound",
            "PasswordAuthentication no",
            "ChallengeResponseAuthentication no",
            "IdentitiesOnly TRUE",
            "IdentityFile none",
            "CertificateFile ~/c-cert.pub"
        );

        Assert.Equal(["password", "publickey"], config.PreferredAuthentications);
        Assert.Equal(
            (true, false, false, true),
            (config.KeyLogin, config.PasswordLogin, config.InteractiveLogin, config.IdentitiesOnly)
        );
        Assert.Empty(config.IdentityFiles!);
        Assert.Equal([In("c-cert.pub")], config.CertificateFiles.Select(file => file.Value));
    }

    [Theory]
    [InlineData("none", "")]
    [InlineData("SSH_AUTH_SOCK", "mock-usual")]
    [InlineData("$MOCK_AGENT", "mock-other")]
    [InlineData("$NOT_SET", null)]
    [InlineData(@"\\.\pipe\mock", @"\\.\pipe\mock")]
    public async Task Agent(string value, string? expected)
    {
        var config = await MockConfig
            .With("IdentityAgent " + value.Replace(@"\", @"\\", StringComparison.Ordinal))
            .ReadAsync(
                MockConfig.Query() with
                {
                    Environment = new Dictionary<string, string>
                    {
                        ["SSH_AUTH_SOCK"] = "mock-usual",
                        ["MOCK_AGENT"] = "mock-other",
                    },
                }
            );

        Assert.Equal(expected, config.IdentityAgent?.Value);
        Assert.Equal(expected is null ? 1 : 0, config.Notes.Count);
    }

    [Theory]
    [InlineData("ProxyJump a,u@b:23", "a|u@b:23", null)]
    [InlineData("ProxyJump %r@gate.%h", "me@gate.x", null)]
    [InlineData("ProxyJump none", null, null)]
    [InlineData("ProxyCommand nc \"%h\"  %p # x", null, "nc \"%h\"  %p # x")]
    [InlineData("ProxyCommand = = nc", null, "nc")]
    [InlineData("ProxyJump a\nProxyCommand nc", "a", null)]
    [InlineData("ProxyCommand nc\nProxyJump a", null, "nc")]
    [InlineData("ProxyCommand none\nProxyJump a", null, null)]
    [InlineData("ProxyJump none\nProxyCommand nc", null, "nc")]
    public async Task The_first_line_decides_how_to_reach_the_host(
        string lines,
        string? jumps,
        string? command
    )
    {
        var config = await MockConfig.For("x", lines);

        Assert.True(config.StatesRoute);
        Assert.Equal(jumps, config.Jumps is { } all ? string.Join('|', all.Value) : null);
        Assert.Equal(command, config.ProxyCommand?.Value);
    }

    [Fact]
    public async Task Tunnels()
    {
        var config = await MockConfig.For(
            "x",
            "LocalForward 8080 h:80",
            "LocalForward *:81 [::1]:82",
            "RemoteForward localhost:0 h:80",
            "DynamicForward :1080",
            "LocalForward /mock/socket h:1",
            "RemoteForward 9000"
        );

        Assert.Equal(
            [
                new(ConfigForwardKind.Local, null, 8080, "h", 80),
                new(ConfigForwardKind.Local, "*", 81, "::1", 82),
                new(ConfigForwardKind.Remote, "localhost", 0, "h", 80),
                new(ConfigForwardKind.Dynamic, "*", 1080, null, 0),
            ],
            config.Forwards.Select(each => each.Value)
        );
        Assert.Equal([5, 6], config.Notes.Select(note => note.Source.Line));
        Assert.All(config.Notes, note => Assert.Equal(ConfigNoteKind.Unusable, note.Kind));
    }

    [Fact]
    public async Task Tunnels_can_be_cleared() =>
        Assert.Empty(
            (await MockConfig.For("x", "LocalForward 1 h:1", "ClearAllForwardings yes")).Forwards
        );

    [Fact]
    public async Task Command_and_refusal()
    {
        var config = await MockConfig.For(
            "x",
            "RemoteCommand top -u %r # all",
            "RefuseConnection \"use the new host\""
        );

        Assert.Equal("top -u me # all", config.RemoteCommand!.Value);
        Assert.Equal("use the new host", config.Refusal!.Value);
        Assert.Null((await MockConfig.For("x", "RemoteCommand none")).RemoteCommand);
    }

    [Fact]
    public async Task Only_named_variables_are_sent()
    {
        var config = await MockConfig
            .With("SetEnv A_X=set", "SendEnv A_* B", "SendEnv -A_Y", "SendEnv *")
            .ReadAsync(
                MockConfig.Query() with
                {
                    Environment = new Dictionary<string, string>
                    {
                        ["A_X"] = "1",
                        ["A_Y"] = "2",
                        ["A_Z"] = "3",
                        ["A_BAD"] = "4\n",
                        ["B"] = "5",
                        ["MOCK_TOKEN"] = "6",
                    },
                }
            );

        // "-A_Y" takes back a pattern that it matches as a whole, not a name.
        Assert.Equal(
            ["A_X=set", "A_Y=2", "A_Z=3", "B=5"],
            config.Variables.Select(each => $"{each.Name}={each.Value}")
        );
        Assert.Equal(["SendEnv"], config.Notes.Select(note => note.Keyword));
    }

    [Theory]
    [InlineData("SendEnv A_* B\nSendEnv -A*", "B")]
    [InlineData("SendEnv A_* B\nSendEnv -*", "")]
    [InlineData("SendEnv ??", "")]
    public async Task A_minus_takes_back_patterns(string lines, string expected)
    {
        var config = await MockConfig
            .With(lines)
            .ReadAsync(
                MockConfig.Query() with
                {
                    Environment = new Dictionary<string, string>
                    {
                        ["A_X"] = "1",
                        ["B"] = "2",
                        ["CD"] = "3",
                    },
                }
            );

        Assert.Equal(expected, string.Join(' ', config.Variables));
    }

    /// <summary>What the command line or a saved host says counts for conditions and tokens too.</summary>
    [Fact]
    public async Task The_user_and_port_of_the_query_count_first()
    {
        var config = await MockConfig
            .With("User file", "Port 1", "Match user typed", "IdentityFile ~/%r-%p")
            .ReadAsync(MockConfig.Query() with { User = "typed", Port = 24 });

        Assert.Equal([In("typed-24")], config.IdentityFiles!.Select(file => file.Value));
    }

    [Fact]
    public async Task Tokens_and_dots_in_a_path_are_resolved() =>
        Assert.Equal(
            [In("desk"), In("b")],
            (
                await MockConfig.For("x", "IdentityFile ~/%L", "IdentityFile ~/a/../b")
            ).IdentityFiles!.Select(file => file.Value)
        );

    [Fact]
    public async Task An_equal_tunnel_and_an_empty_way_to_log_in_do_not_count()
    {
        var config = await MockConfig.For(
            "x",
            "LocalForward 1 h:1",
            "LocalForward 1 h:1",
            "PreferredAuthentications password,,publickey"
        );

        Assert.Single(config.Forwards);
        Assert.Equal(["password", "publickey"], config.PreferredAuthentications);
    }

    [Fact]
    public async Task A_time_is_at_most_a_year() =>
        Assert.Equal(
            TimeSpan.FromDays(365),
            (await MockConfig.For("x", "ConnectTimeout 99999999999999999999w9")).ConnectTimeout
        );

    [Fact]
    public async Task Texts_of_the_types_hold_no_values()
    {
        var config = await MockConfig.For("x", "ProxyCommand nc mock-secret", "Port 1");

        Assert.Equal("x", config.ToString());
        Assert.DoesNotContain("mock-secret", config.ProxyCommand!.ToString(), default);
        Assert.Equal("x", MockConfig.Query().ToString());
        var failure = await MockConfig.FailAsync("Port mock-secret");
        Assert.DoesNotContain("mock-secret", failure.ToString(), default);
    }
}
