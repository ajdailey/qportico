using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Tests.Connection;

/// <summary>Jump hosts, what ends an attempt, and what no file can turn on.</summary>
public sealed class TargetBuilderRouteTests : IDisposable
{
    private readonly BuilderFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<string[]> Route(string destination, params string[] lines) =>
        [
            .. BuilderFixture
                .Route(await _fixture.Target(destination, lines))
                .Select(host => host.ToString()),
        ];

    private int Reads => _fixture.Files.Read.Count(path => path == _fixture.Files.UserFile);

    /// <summary>The route is listed from the destination back to this computer.</summary>
    [Fact]
    public async Task Each_jump_host_has_its_own_block() =>
        Assert.Equal(
            ["local@x:22", "b@two.example:22", "typed@one.example:2200"],
            await Route(
                "x",
                "Host x",
                "ProxyJump typed@one,ssh://two",
                "Host one",
                "Hostname one.example",
                "User a",
                "Port 2200",
                "Host two",
                "Hostname two.example",
                "User b"
            )
        );

    [Fact]
    public async Task Only_the_first_of_a_chain_follows_its_own_route() =>
        Assert.Equal(
            ["local@x:22", "local@two:22", "local@one:22", "local@zero:22"],
            await Route(
                "x",
                "Host x",
                "ProxyJump one,two",
                "Host one",
                "ProxyJump zero",
                "Host two",
                "ProxyCommand mock"
            )
        );

    [Fact]
    public async Task None_means_a_direct_connection() =>
        Assert.Equal(
            ["local@x:22"],
            await Route("x", "Host x", "ProxyJump none", "Host *", "ProxyJump one")
        );

    /// <summary>A pasted destination could otherwise choose the first host of the route.</summary>
    [Fact]
    public async Task A_user_name_with_a_comma_adds_no_host() =>
        Assert.Equal(
            ["evil.example,ann@db:22", "evil.example,ann@gate:22", "local@one:22"],
            await Route("evil.example,ann@db", "Host db", "ProxyJump one,%r@gate")
        );

    /// <summary>The answer of the user holds for this key: it must change with whatever could change the route.</summary>
    [Fact]
    public async Task The_key_of_a_doubt_is_that_of_its_lines_and_files()
    {
        async Task<string> Key(string destination, params string[] lines) =>
            (await _fixture.Plan(destination, lines)).Doubt!.Key;

        string[] file = ["Match exec mock", "ProxyJump gate", "Host y", "ProxyJmp a"];
        var one = await Key("x", file);

        Assert.Equal(one, await Key("z", file));
        Assert.NotEqual(one, await Key("y", file));
        Assert.NotEqual(one, await Key("x", ["Match exec mock", "ProxyJump gat", .. file[2..]]));
        _fixture.Files.Set(MockConfigFiles.ComputerFile, "# changed");
        Assert.NotEqual(one, await Key("x", file));
        Assert.Null((await _fixture.Plan("x", "Ciphers mock")).Doubt);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("X.")]
    public async Task A_loop_ends_while_the_files_are_read(string again)
    {
        var failure = await Assert.ThrowsAsync<SshException>(() =>
            Route("x", "Host x", "ProxyJump one", "Host one", $"ProxyJump {again}")
        );

        Assert.Equal(SshFailure.JumpLoop, failure.Failure);
        Assert.Equal(again, failure.JumpHost!.Host);
        Assert.Equal(3, Reads);
    }

    /// <summary>Each host names the next, without end.</summary>
    [Fact]
    public async Task A_route_without_an_end_is_cut_at_the_bound()
    {
        var failure = await Assert.ThrowsAsync<SshException>(() =>
            Route("x", "Hostname %hx", "ProxyJump %h")
        );

        Assert.Equal((SshFailure.JumpLoop, null), (failure.Failure, failure.JumpHost));
        Assert.Equal(SshJump.MostHosts, Reads);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public async Task The_bound_counts_the_destination(int jumps, bool fits)
    {
        string[] lines =
        [
            "Host x",
            $"ProxyJump {string.Join(',', Enumerable.Range(0, jumps).Select(each => $"h{each}"))}",
        ];

        if (fits)
        {
            Assert.Equal(SshJump.MostHosts, (await Route("x", lines)).Length);
            return;
        }
        await Assert.ThrowsAsync<SshException>(() => Route("x", lines));
        Assert.Equal(1, Reads);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("ssh://one/path")]
    [InlineData("ssh://me;fingerprint=mock@one")]
    [InlineData("ssh://%%6fne")]
    [InlineData("one:0")]
    [InlineData("-one")]
    public async Task A_jump_host_that_names_no_host_ends_the_attempt(string entry)
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target("x", "Host x", $"ProxyJump {entry}")
        );

        Assert.Equal((ConfigProblem.Damaged, 2), (failure.Config, failure.Line));
    }

    [Theory]
    [InlineData("one.example/", "one.example", null, null)]
    [InlineData("me@one:33", "one", "me", 33)]
    [InlineData("me@[2001:db8::1]:33", "2001:db8::1", "me", 33)]
    public void An_address_names_a_jump_host(string text, string host, string? user, int? port) =>
        Assert.Equal(new Destination(host, user, port), JumpName.Parse("SSH://" + text));

    /// <summary>A direct connection would show the local network where the user goes.</summary>
    [Theory]
    [InlineData("x")]
    [InlineData("behind")]
    public async Task A_command_that_cannot_run_ends_the_attempt_without_its_text(
        string destination
    )
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target(
                destination,
                "Host x",
                "ProxyCommand mock --password flagword | other",
                "Host behind",
                "ProxyJump x"
            )
        );

        Assert.Equal(
            (PlanProblem.CommandLine, ProxyCommandProblem.NeedsShell, _fixture.Files.UserFile, 2),
            (failure.Problem, failure.Command, failure.Path, failure.Line)
        );
        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _fixture.Log.Text, StringComparison.Ordinal);
    }

    /// <summary>The program connects to the first host alone, with the values of that one.</summary>
    [Fact]
    public async Task A_command_is_the_route_of_the_host_that_names_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode of a file.");
        var program = _fixture.Ssh("mock");
        await File.WriteAllTextAsync(program, "", TestContext.Current.CancellationToken);
        UnixMode.Set(program, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        _fixture.Environment["PATH"] = Path.GetDirectoryName(program)!;
        _fixture.Environment["MOCK"] = "flagword";

        var target = await _fixture.Target(
            "behind",
            "Host x",
            "Hostname real.example",
            "User you",
            "Port 2200",
            "ProxyCommand  mock -W [%h]:%p '%n %r'",
            "Host behind",
            "ProxyJump x"
        );

        var jump = Assert.IsType<SshJump>(target.Route).Host;
        var route = Assert.IsType<SshProgram>(jump.Route);
        Assert.Equal(program, route.Path);
        Assert.Equal(["-W", "[real.example]:2200", "x you"], route.Arguments);
        Assert.Equal("mock -W [%h]:%p '%n %r'", route.Line);
        Assert.Equal((_fixture.Files.UserFile, 5), (route.Source.Path, route.Source.Line));
        Assert.Equal(_fixture.Environment, route.Environment);
        Assert.True(Path.IsPathFullyQualified(route.Folder));
        Assert.DoesNotContain("flagword", _fixture.Log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_can_start_in_the_home_folder_and_name_a_domain()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode of a file.");
        var program = _fixture.Ssh("mock");
        await File.WriteAllTextAsync(program, "", TestContext.Current.CancellationToken);
        UnixMode.Set(program, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var target = await _fixture.Target(@"CORP\me@x", "Host x", "ProxyCommand ~/.ssh/mock '%r'");

        var route = Assert.IsType<SshProgram>(target.Route);
        Assert.Equal(program, route.Path);
        Assert.Equal([@"CORP\me"], route.Arguments);
        Assert.Equal("~/.ssh/mock '%r'", route.Line);
    }

    [Fact]
    public async Task A_command_without_its_program_ends_the_attempt()
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target("x", "ProxyCommand mock %h")
        );

        Assert.Equal(ProxyCommandProblem.NotFound, failure.Command);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("behind")]
    public async Task A_refusal_ends_the_attempt_with_its_text(string destination)
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target(
                destination,
                "Host x",
                "RefuseConnection \"use the other one\"",
                "Host behind",
                "ProxyJump x"
            )
        );

        Assert.Equal(
            (PlanProblem.Refused, 2, "use the other one"),
            (failure.Problem, failure.Line, failure.Text)
        );
    }

    [Fact]
    public async Task A_damaged_line_ends_the_attempt_with_its_place()
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target("x", "Port flagword")
        );

        Assert.Equal(
            (PlanProblem.Config, ConfigProblem.Damaged, _fixture.Files.UserFile, 1),
            (failure.Problem, failure.Config, failure.Path, failure.Line)
        );
        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Nothing in a file turns these on, also not for a jump host.</summary>
    [Theory]
    [InlineData("ForwardAgent yes")]
    [InlineData("GSSAPIAuthentication yes")]
    [InlineData("GSSAPIDelegateCredentials yes")]
    [InlineData("PreferredAuthentications gssapi-with-mic,password")]
    [InlineData("Ciphers aes128-cbc,3des-cbc")]
    [InlineData("MACs hmac-sha1")]
    [InlineData("KexAlgorithms diffie-hellman-group1-sha1")]
    [InlineData("HostKeyAlgorithms ssh-rsa")]
    [InlineData("PubkeyAcceptedAlgorithms +ssh-rsa")]
    [InlineData("RequiredRSASize 1024")]
    [InlineData("StrictHostKeyChecking no")]
    [InlineData("StrictHostKeyChecking off")]
    [InlineData("StrictHostKeyChecking accept-new")]
    [InlineData("NoHostAuthenticationForLocalhost yes")]
    [InlineData("VerifyHostKeyDNS yes")]
    [InlineData("UpdateHostKeys yes")]
    public async Task No_file_makes_a_connection_weaker(string line)
    {
        var plain = await _fixture.Target("x", "Host x", "ProxyJump one");
        _fixture.Files.Set(MockConfigFiles.ComputerFile, line);

        var target = await _fixture.Target("x", "Match all", line, "Host x", "ProxyJump one");

        SshTarget[] hosts = [.. BuilderFixture.Route(target)];
        Assert.Equal(2, hosts.Length);
        foreach (var (host, usual) in hosts.Zip(BuilderFixture.Route(plain)))
        {
            Assert.Null(host.AgentForwarding);
            Assert.False(host.AllowWeak);
            Assert.DoesNotContain(host.Credentials, each => each is SshKerberosCredential);
            Assert.Equal(usual.Required, host.Required);
            Assert.Null(host.KeyName);
            Assert.Equal(usual.KnownHosts, host.KnownHosts);
            Assert.Equal(usual.SharedKnownHosts, host.SharedKnownHosts);
        }
    }

    /// <summary>The jump host is what it is without the lines of the destination's block.</summary>
    [Theory]
    [InlineData("IdentityFile ~/.ssh/secret")]
    [InlineData("CertificateFile ~/.ssh/secret-cert.pub")]
    [InlineData("User other")]
    [InlineData("Port 2222")]
    [InlineData("IdentityAgent ~/.ssh/other")]
    [InlineData("IdentitiesOnly yes")]
    [InlineData("SetEnv MOCK=flagword")]
    [InlineData("SendEnv MOCK*")]
    [InlineData("RemoteCommand mock")]
    [InlineData("LocalForward 8080 db:1")]
    [InlineData("HostKeyAlias shared")]
    [InlineData("UserKnownHostsFile ~/other")]
    [InlineData("PreferredAuthentications password")]
    [InlineData("ConnectTimeout 3")]
    public async Task A_jump_host_gets_nothing_of_the_destinations_block(string line)
    {
        _fixture.Environment["MOCK"] = "flagword";
        await File.WriteAllTextAsync(
            _fixture.Ssh("agent"),
            "",
            TestContext.Current.CancellationToken
        );
        _fixture.Environment["SSH_AUTH_SOCK"] = _fixture.Ssh("agent");
        var plain = await _fixture.Target("one");

        var target = await _fixture.Target("x", "Host x", "ProxyJump one", line);

        var jump = Assert.IsType<SshJump>(target.Route).Host;
        Assert.Equal(plain.ToString(), jump.ToString());
        Assert.Equal(plain.Credentials, jump.Credentials);
        Assert.Equal(plain.Certificates, jump.Certificates);
        Assert.Equal(plain.KnownHosts, jump.KnownHosts);
        Assert.Equal(plain.KeyName, jump.KeyName);
        Assert.Equal(plain.Timeout, jump.Timeout);
        Assert.Null(jump.AgentForwarding);
        Assert.Empty(jump.Variables);
        Assert.Null(jump.StartCommand);
    }

    /// <summary>No program runs there, and a tunnel would open on the wrong connection.</summary>
    [Fact]
    public async Task The_programs_and_tunnels_of_a_jump_hosts_own_block_do_not_count()
    {
        var plan = await _fixture.Plan(
            "x",
            "Host x",
            "ProxyJump one",
            "Host one",
            "RemoteCommand mock",
            "SetEnv A=b",
            "LocalForward 8080 db:1"
        );

        var jump = Assert.IsType<SshJump>(plan.Target.Route).Host;
        Assert.Empty(plan.Tunnels);
        Assert.Empty(jump.Variables);
        Assert.Null(jump.StartCommand);
        Assert.Null(plan.Target.StartCommand);
    }

    [Fact]
    public async Task A_line_for_every_host_of_the_route_gives_one_note() =>
        Assert.Single(
            (await _fixture.Plan("x", "ForwardAgent yes", "Host x", "ProxyJump one")).Notes
        );
}
