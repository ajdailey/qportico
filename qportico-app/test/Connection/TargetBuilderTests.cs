using System.Net.Sockets;
using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Connection;

/// <summary>What wins, and what each setting of the files does.</summary>
public sealed class TargetBuilderTests : IDisposable
{
    private readonly BuilderFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static string[] Ways(SshTarget target) =>
        [.. target.Credentials.Select(each => each.GetType().Name[3..^10])];

    private Task Create(string name) =>
        File.WriteAllTextAsync(_fixture.Ssh(name), "", TestContext.Current.CancellationToken);

    [Fact]
    public async Task Without_a_file_the_defaults_count()
    {
        await Create("id_rsa");

        var plan = await _fixture.Plan("river");

        var target = plan.Target;
        Assert.Equal(("river", "local", 22), (target.Host, target.User, target.Port));
        Assert.Equal(
            [
                new SshKeyFileCredential(_fixture.Ssh("id_rsa")),
                new SshInteractiveCredential(),
                new SshPasswordCredential(),
            ],
            target.Credentials
        );
        Assert.Equal(
            [_fixture.Ssh("known_hosts"), _fixture.Ssh("known_hosts2")],
            target.KnownHosts
        );
        Assert.Equal(
            [
                Path.Combine(MockConfigFiles.Computer, "ssh_known_hosts"),
                Path.Combine(MockConfigFiles.Computer, "ssh_known_hosts2"),
            ],
            target.SharedKnownHosts
        );
        Assert.Equal(
            (TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)),
            (target.Timeout, target.KeepAlive)
        );
        Assert.Equal([new SshVariable("COLORTERM", "truecolor")], target.Variables);
        Assert.Null(target.Route);
        Assert.Null(target.StartCommand);
        Assert.Empty(plan.Tunnels);
        Assert.Empty(plan.Notes);
    }

    [Theory]
    [InlineData("alias", "file", 1111)]
    [InlineData("typed@alias", "typed", 1111)]
    [InlineData("alias:22", "file", 22)]
    [InlineData("typed@alias:33", "typed", 33)]
    public async Task What_is_typed_wins_over_the_file(string typed, string user, int port)
    {
        var target = await _fixture.Target(
            typed,
            "Host alias",
            "Hostname river.example",
            "User file",
            "Port 1111"
        );

        Assert.Equal(("river.example", user, port), (target.Host, target.User, target.Port));
    }

    [Fact]
    public async Task The_users_file_wins_over_the_computers()
    {
        _fixture.Files.Set(
            MockConfigFiles.ComputerFile,
            "User shared",
            "Port 2222",
            "SetEnv A=shared"
        );

        var target = await _fixture.Target("x", "User file");

        Assert.Equal(("file", 2222), (target.User, target.Port));
        Assert.Contains(new SshVariable("A", "shared"), target.Variables);
    }

    [Theory]
    [InlineData("PreferredAuthentications password,publickey", "Password KeyFile")]
    [InlineData("PreferredAuthentications password,gssapi-with-mic,password", "Password")]
    [InlineData("PubkeyAuthentication no", "Interactive Password")]
    [InlineData("PasswordAuthentication no", "KeyFile Interactive")]
    [InlineData("KbdInteractiveAuthentication no", "KeyFile Password")]
    public async Task The_file_orders_and_removes_ways_to_log_in(string line, string expected) =>
        Assert.Equal(
            expected.Split(' '),
            Ways(await _fixture.Target("x", line, "IdentityFile ~/.ssh/mine"))
        );

    [Fact]
    public async Task Key_files_of_the_file_replace_the_defaults()
    {
        await Create("id_rsa");
        await Create("agent");
        _fixture.Environment["SSH_AUTH_SOCK"] = _fixture.Ssh("agent");

        var target = await _fixture.Target(
            "x",
            "IdentityFile ~/.ssh/one",
            "IdentityFile ~/.ssh/two",
            "CertificateFile ~/.ssh/one-cert.pub",
            "IdentitiesOnly yes"
        );

        string[] files = [_fixture.Ssh("one"), _fixture.Ssh("two")];
        Assert.Equal(
            files,
            target.Credentials.OfType<SshKeyFileCredential>().Select(each => each.Path)
        );
        Assert.Equal(files, Assert.IsType<SshAgentCredential>(target.Credentials[0]).Only);
        Assert.Equal([_fixture.Ssh("one-cert.pub")], target.Certificates);
    }

    /// <summary>The usual agent could offer a key that the user keeps from this host.</summary>
    [Theory]
    [InlineData("none", null)]
    [InlineData("~/.ssh/other", "other")]
    [InlineData("~/.ssh", null)]
    [InlineData(@"\\\\.\\pipe\\mock", @"\\.\pipe\mock")]
    public async Task The_file_chooses_the_agent(string agent, string? expected)
    {
        await Create("agent");
        _fixture.Environment["SSH_AUTH_SOCK"] = _fixture.Ssh("agent");

        var target = await _fixture.Target("x", $"IdentityAgent {agent}");

        Assert.Equal(
            expected == "other" ? _fixture.Ssh("other") : expected,
            target.Credentials.OfType<SshAgentCredential>().SingleOrDefault()?.Address
        );
        Assert.Equal(expected is not null, target.Credentials[0] is SshAgentCredential);
    }

    [Fact]
    public async Task A_key_file_that_cannot_be_used_is_left_out()
    {
        var target = await _fixture.Target("x", "IdentityFile ~/.ssh", "IdentityFile ~/.ssh/one");

        Assert.Equal(
            [new SshKeyFileCredential(_fixture.Ssh("one"))],
            target.Credentials.OfType<SshKeyFileCredential>()
        );
        Assert.Contains("line 1", _fixture.Log.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_file_decides_how_the_hosts_key_is_checked()
    {
        var target = await _fixture.Target(
            "x",
            "UserKnownHostsFile ~/one ~/two",
            "GlobalKnownHostsFile none",
            "RevokedHostKeys ~/revoked",
            "HostKeyAlias shared",
            "StrictHostKeyChecking yes",
            "HashKnownHosts yes"
        );

        Assert.Equal(["one", "two"], target.KnownHosts.Select(Path.GetFileName));
        Assert.Empty(target.SharedKnownHosts);
        Assert.Equal("revoked", Path.GetFileName(target.RevokedKeys));
        Assert.Equal("shared", target.KeyName);
        Assert.True(target.KnownHostsOnly);
        Assert.True(target.HashNames);
    }

    [Theory]
    [InlineData("UserKnownHostsFile ~/.ssh")]
    [InlineData("GlobalKnownHostsFile ~/.ssh")]
    [InlineData("RevokedHostKeys ~/.ssh")]
    public async Task A_file_for_the_check_that_cannot_be_used_ends_the_attempt(string line)
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target("x", "# mock", line)
        );

        Assert.Equal(
            (PlanProblem.Config, ConfigProblem.Damaged, _fixture.Files.UserFile, 2),
            (failure.Problem, failure.Config, failure.Path, failure.Line)
        );
    }

    [Fact]
    public async Task The_file_sets_times_and_the_kind_of_address()
    {
        var target = await _fixture.Target(
            "x",
            "ConnectTimeout 3",
            "ServerAliveInterval 0",
            "AddressFamily inet6"
        );

        Assert.Equal(TimeSpan.FromSeconds(3), target.Timeout);
        Assert.Equal(TimeSpan.Zero, target.KeepAlive);
        Assert.Equal(AddressFamily.InterNetworkV6, target.AddressFamily);
    }

    /// <summary>A timer does not take every time the file can state.</summary>
    [Fact]
    public async Task A_very_long_time_is_cut()
    {
        var target = await _fixture.Target("x", "ConnectTimeout 300d", "ServerAliveInterval 300d");

        Assert.Equal(TargetBuilder.LongestTime, target.Timeout);
        Assert.Equal(TargetBuilder.LongestTime, target.KeepAlive);
    }

    [Theory]
    [InlineData("SetEnv COLORTERM=24bit")]
    [InlineData("SendEnv COLORTERM")]
    public async Task The_file_wins_over_our_own_variable(string line)
    {
        _fixture.Environment["COLORTERM"] = "24bit";

        var target = await _fixture.Target("x", line);

        Assert.Equal([new SshVariable("COLORTERM", "24bit")], target.Variables);
    }

    [Fact]
    public async Task Only_variables_the_user_has_are_sent()
    {
        _fixture.Environment["MOCK_A"] = "a";

        var target = await _fixture.Target("x", "SendEnv MOCK_*", "SendEnv OTHER");

        Assert.Equal(["COLORTERM", "MOCK_A"], target.Variables.Select(each => each.Name).Order());
    }

    /// <summary>One more would be refused, and the connection with it.</summary>
    [Fact]
    public async Task Our_own_variable_gives_way_to_a_full_list()
    {
        var all = Enumerable.Range(0, SshTarget.MostVariables).Select(each => $"V{each}=x");

        var target = await _fixture.Target("x", $"SetEnv {string.Join(' ', all)}");

        Assert.Equal(SshTarget.MostVariables, target.Variables.Count);
        Assert.DoesNotContain(target.Variables, each => each.Name == "COLORTERM");
    }

    [Fact]
    public async Task The_command_runs_in_place_of_the_shell() =>
        Assert.Equal(
            "mock --as local",
            (await _fixture.Target("x", "RemoteCommand mock --as %r")).StartCommand
        );

    [Fact]
    public async Task A_command_that_cannot_be_sent_ends_the_attempt_without_its_text()
    {
        var failure = await Assert.ThrowsAsync<PlanException>(() =>
            _fixture.Target("x", "RemoteCommand mock flagword\u0001")
        );

        Assert.Equal((PlanProblem.Config, 1), (failure.Problem, failure.Line));
        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tunnels_and_notes_come_with_the_plan()
    {
        var plan = await _fixture.Plan(
            "x",
            "LocalForward 8080 db.example:5432",
            "Mock flagword",
            "ForwardX11 yes"
        );

        Assert.Equal(
            new ConfigForward(ConfigForwardKind.Local, null, 8080, "db.example", 5432),
            Assert.Single(plan.Tunnels).Value
        );
        Assert.Equal([2, 3], plan.Notes.Select(note => note.Source.Line).Order());
        Assert.Contains("line 2: Mock has no effect", _fixture.Log.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _fixture.Log.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("home")]
    public Task An_unknown_home_folder_does_not_become_the_current_folder(string home) =>
        Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            new TargetBuilder(
                new SessionServices(null!, null!, home, "local", new Dictionary<string, string>()),
                new LinuxTraits(),
                _fixture.Log,
                new()
            ).BuildAsync(Destination.Parse("river")!, TestContext.Current.CancellationToken)
        );

    /// <summary>A system without an answer must not make the program read the current folder.</summary>
    [Fact]
    public async Task A_relative_folder_of_the_computer_is_not_read()
    {
        _fixture.Computer = "ssh";
        var plan = await _fixture.Plan("x");

        Assert.All(_fixture.Files.Read, path => Assert.True(Path.IsPathFullyQualified(path)));
        Assert.Empty(plan.Target.SharedKnownHosts);
    }
}
