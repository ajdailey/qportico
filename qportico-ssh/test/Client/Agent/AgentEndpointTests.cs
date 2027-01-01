using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Agent.Platform;
using QPortico.Ssh.Tests.Client.HostKeys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Agent;

/// <summary>Where the agent is, on each platform.</summary>
public sealed class AgentEndpointTests
{
    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("", null, 0)]
    [InlineData("/run/agent", "/run/agent", 0)]
    [InlineData("run/agent", null, 1)]
    public void On_Unix_the_variable_names_a_socket(string? variable, string? expected, int lines)
    {
        var log = new TestLog();

        var found = Find(variable, new LinuxTraits(), log);

        Assert.Equal(lines, log.Lines.Count);

        Assert.Equal(expected, found.SingleOrDefault()?.Name);
        Assert.All(found, each => Assert.IsType<UnixAgent>(each));
    }

    /// <summary>An address of the settings replaces the usual agents, also when it is of no use.</summary>
    [Theory]
    [InlineData("/run/mock", false, "/run/mock")]
    [InlineData("run/mock", false, null)]
    [InlineData("", false, null)]
    [InlineData(@"\\.\pipe\mock", true, @"\\.\pipe\mock")]
    [InlineData("//./pipe/mock", true, @"\\.\pipe\mock")]
    [InlineData(@"\\other\pipe\mock", true, null)]
    [InlineData("", true, null)]
    public void The_settings_can_name_another_agent(string address, bool windows, string? expected)
    {
        var log = new TestLog();

        var found = AgentEndpoint.Find(
            address,
            windows ? new WindowsTraits() : new LinuxTraits(),
            log
        );

        Assert.Equal(expected, found.SingleOrDefault()?.Name);
        Assert.Equal(expected is null ? 1 : 0, log.Lines.Count);
    }

    private static readonly string _digits = new('a', 64);

    private static readonly string _pageant = $"pageant.{Environment.UserName}.{_digits}";

    /// <summary>Pageant goes first, and a missing pipe of the system's agent does not hold the login.</summary>
    [Theory]
    [InlineData(null, false, false, "openssh-ssh-agent")]
    [InlineData(null, false, true, "openssh-ssh-agent")]
    [InlineData(null, true, true, "pageant,openssh-ssh-agent")]
    [InlineData(null, true, false, "pageant")]
    [InlineData(@"\\.\pipe\mock", true, true, "mock")]
    public void On_Windows_Pageant_goes_before_the_systems_agent(
        string? variable,
        bool hasPageant,
        bool hasSystem,
        string expected
    )
    {
        List<string> pipes = ["other"];
        if (hasSystem)
        {
            pipes.Add("openssh-ssh-agent");
        }
        if (hasPageant)
        {
            pipes.Add(_pageant);
        }

        var found = Find(variable, new WindowsTraits(), new TestLog(), () => pipes);

        Assert.Equal(
            expected.Split(',').Select(each => each == "pageant" ? _pageant : each),
            found.Select(each => each.Name[@"\\.\pipe\".Length..])
        );
    }

    [Fact]
    public void A_list_of_pipes_that_cannot_be_read_leaves_the_systems_agent()
    {
        var log = new TestLog();

        var found = Find(null, new WindowsTraits(), log, () =>
            throw new UnauthorizedAccessException("refused")
        );

        Assert.Equal(@"\\.\pipe\openssh-ssh-agent", Assert.Single(found).Name);
        Assert.Equal(["Did not look for Pageant: refused"], log.Lines);
    }

    /// <summary>The pipes of other users, and names that only look similar.</summary>
    [Fact]
    public void Only_pipes_named_for_the_user_can_be_Pageants()
    {
        string[] names =
        [
            $"Pageant.Me.{_digits.ToUpperInvariant()}",
            $"pageant.me.{_digits}0",
            $"pageant.me.{_digits[1..]}",
            $"pageant.me.{_digits[1..]}g",
            $"pageant.me.{_digits[1..]}\\",
            $"pageant.you.{_digits}",
            $"pageant.me.you.{_digits}",
            $"xpageant.me.{_digits}",
            "pageant",
            "",
        ];

        Assert.Equal([names[0]], PageantPipes.Of(names, "me"));
        Assert.Equal(8, PageantPipes.Of(Enumerable.Repeat(names[0], 100), "me").Count);
    }

    [Fact]
    public async Task The_list_of_pipes_has_the_name_of_an_open_one()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "There are no such pipes here.");
        var user = $"qportico-{Guid.NewGuid():N}";
        await using var server = new NamedPipeServerStream($"pageant.{user}.{_digits}");

        Assert.Equal([$"pageant.{user}.{_digits}"], PageantPipes.Of(PageantPipes.List(), user));
    }

    /// <summary>A pipe of another computer would get the user's requests.</summary>
    [Theory]
    [InlineData(null, @"\\.\pipe\openssh-ssh-agent")]
    [InlineData("", @"\\.\pipe\openssh-ssh-agent")]
    [InlineData(@"\\.\pipe\mock", @"\\.\pipe\mock")]
    [InlineData("//./pipe/mock", @"\\.\pipe\mock")]
    [InlineData(@"\\.\PIPE\mock", @"\\.\pipe\mock")]
    [InlineData(@"\\server\pipe\mock", null)]
    [InlineData(@"\\.\pipe\", null)]
    [InlineData(@"\\.\pipe\..\..\mock", null)]
    [InlineData("/run/ssh-mock/agent", null)]
    [InlineData(@"C:\mock", null)]
    public void On_Windows_only_a_pipe_of_this_computer_is_an_agent(
        string? variable,
        string? expected
    )
    {
        var log = new TestLog();

        var found = Find(variable, new WindowsTraits(), log);

        Assert.Equal(expected, found.SingleOrDefault()?.Name);
        Assert.All(found, each => Assert.IsType<WindowsAgent>(each));
        // An agent the user has named is not left out without a word.
        Assert.Equal(expected is null ? 1 : 0, log.Lines.Count);
    }

    /// <summary>The system, the administrators and the user; nobody else, and not an unknown owner.</summary>
    [Theory]
    [InlineData("S-1-5-18", true)]
    [InlineData("S-1-5-32-544", true)]
    [InlineData("S-1-5-21-1-2-3-1001", true)]
    [InlineData("S-1-5-21-1-2-3-1002", false)]
    [InlineData("S-1-5-32-545", false)]
    [InlineData("S-1-1-0", false)]
    [InlineData(null, false)]
    public void A_pipe_of_another_account_is_not_trusted(string? owner, bool expected) =>
        Assert.Equal(expected, WindowsAgent.IsTrusted(owner, "S-1-5-21-1-2-3-1001"));

    [Fact]
    public void Without_an_account_only_the_system_is_trusted()
    {
        Assert.False(WindowsAgent.IsTrusted(null, null));
        Assert.True(WindowsAgent.IsTrusted("S-1-5-18", null));
    }

    [Fact]
    public async Task A_socket_nobody_listens_on_is_an_IO_failure()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The agent is a pipe there.");
        using var folder = new TemporaryFolder();

        await Assert.ThrowsAsync<IOException>(() =>
            new UnixAgent(folder.File("agent"), OsTraits.Current)
                .OpenAsync(CancellationToken.None)
                .Bounded()
        );
        await Assert.ThrowsAsync<IOException>(() =>
            new UnixAgent(folder.File(new string('a', 300)), OsTraits.Current)
                .OpenAsync(CancellationToken.None)
                .Bounded()
        );
    }

    /// <summary>It would learn the user's keys and hosts from the first request.</summary>
    [Fact]
    public async Task A_socket_of_another_account_gets_nothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The agent is a pipe there.");
        using var folder = new TemporaryFolder();
        using var listener = SpecialFiles.MakeSocket(folder.File("agent"));
        listener.Listen();
        var agent = new UnixAgent(folder.File("agent"), new WatchedFiles { OwnPeer = false });

        var e = await Assert.ThrowsAsync<IOException>(() =>
            agent.OpenAsync(CancellationToken.None).Bounded()
        );

        Assert.EndsWith("belongs to another account.", e.Message, StringComparison.Ordinal);
        using var far = await listener.AcceptAsync(CancellationToken.None).AsTask().Bounded();
        Assert.Equal(
            0,
            await far.ReceiveAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
        );
    }

    [Fact]
    public async Task A_socket_connects()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The agent is a pipe there.");
        using var folder = new TemporaryFolder();
        var path = folder.File("agent");
        using var listener = new Socket(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified
        );
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();

        await using var near = await new UnixAgent(path, OsTraits.Current)
            .OpenAsync(CancellationToken.None)
            .Bounded();
        using var far = await listener.AcceptAsync(CancellationToken.None).AsTask().Bounded();
        await near.WriteAsync(new byte[] { 7 }, CancellationToken.None).AsTask().Bounded();
        var got = new byte[1];

        Assert.Equal(1, await far.ReceiveAsync(got, CancellationToken.None).AsTask().Bounded());
        Assert.Equal(7, got[0]);
    }

    [Fact]
    public async Task A_pipe_of_this_account_connects_and_a_missing_one_does_not()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The agent is a socket here.");
        var name = $"qportico-test-{Guid.NewGuid():N}";
        var agent = new WindowsAgent(name);
        var since = Stopwatch.GetTimestamp();
        await Assert.ThrowsAsync<IOException>(() =>
            agent.OpenAsync(CancellationToken.None).Bounded()
        );
        // Every login without an agent waits this long.
        Assert.True(Stopwatch.GetElapsedTime(since) < TimeSpan.FromSeconds(10));
        await using var server = new NamedPipeServerStream(
            name,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 16,
            outBufferSize: 16
        );
        var waiting = server.WaitForConnectionAsync(CancellationToken.None);

        await using var near = await agent.OpenAsync(CancellationToken.None).Bounded();
        await waiting.Bounded();
        // First the read: without room in the pipe a write ends only once someone reads.
        var got = new byte[1];
        var reading = server.ReadAsync(got, CancellationToken.None).AsTask();
        await near.WriteAsync(new byte[] { 7 }, CancellationToken.None).AsTask().Bounded();

        Assert.Equal(1, await reading.Bounded());
        Assert.Equal(7, got[0]);
    }

    private static IReadOnlyList<IAgentEndpoint> Find(
        string? variable,
        OsTraits os,
        TestLog log,
        Func<IEnumerable<string>>? pipes = null
    ) =>
        AgentEndpoint.Find(
            name => name == "SSH_AUTH_SOCK" ? variable : null,
            pipes ?? (() => []),
            os,
            log
        );
}
