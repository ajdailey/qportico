using QPortico.Core.Security;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>What is refused about a way to a host before anything is connected.</summary>
public sealed class JumpChainTests
{
    [Theory]
    [InlineData("mock.example", 22, "someone", true)]
    [InlineData("MOCK.example.", 22, "someone", true)]
    [InlineData("mock.example", 23, "someone", false)]
    [InlineData("mock.example", 22, "Someone", false)]
    [InlineData("mock2.example", 22, "someone", false)]
    public async Task The_same_host_twice_is_refused(
        string host,
        int port,
        string user,
        bool isLoop
    )
    {
        var twice = new SshTarget(host, user, port) { KnownHosts = [] };
        await using var scene = Scene(target => target with { Route = Way(twice, Host(1)) });

        await ExpectAsync(scene, isLoop, isLoop ? twice : null);
    }

    /// <summary>A loop between jump hosts never reaches the destination, and would go on for ever.</summary>
    [Fact]
    public async Task The_same_jump_host_twice_is_refused()
    {
        await using var scene = Scene(target =>
            target with
            {
                Route = Way(Host(1), Host(2), Host(1)),
            }
        );

        await ExpectAsync(scene, isRefused: true, Host(1));
    }

    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public async Task A_way_has_at_most_eight_hosts_with_the_destination(int jumps, bool isRefused)
    {
        var hosts = Enumerable.Range(1, jumps).Select(Host).ToArray();
        await using var scene = Scene(target => target with { Route = Way(hosts) });

        await ExpectAsync(scene, isRefused, twice: null);
    }

    [Fact]
    public async Task A_jump_host_that_contradicts_itself_is_refused()
    {
        var wrong = Host(2) with
        {
            Required = KeyExchangeProtection.HybridPostQuantum,
            AllowWeak = true,
        };
        await using var scene = Scene(target => target with { Route = Way(Host(1), wrong) });

        scene.Begin();

        await Assert.ThrowsAsync<ArgumentException>(() => scene.Login.Bounded());
        Assert.Equal(0, scene.Dials);
    }

    [Fact]
    public async Task An_unknown_kind_of_way_is_refused()
    {
        await using var scene = Scene(target => target with { Route = new MockRoute() });

        scene.Begin();

        await Assert.ThrowsAsync<NotSupportedException>(() => scene.Login.Bounded());
        Assert.Equal(0, scene.Dials);
    }

    private static async Task ExpectAsync(LoginScene scene, bool isRefused, SshTarget? twice)
    {
        scene.Begin();
        if (!isRefused)
        {
            // The first jump host is connected.
            await scene.Host.ReadVersionAsync();
            return;
        }
        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.Equal((SshFailure.JumpLoop, twice), (e.Failure, e.JumpHost));
        Assert.Equal(0, scene.Dials);
        Assert.Empty(scene.Questions.Asked);
    }

    private static LoginScene Scene(Func<SshTarget, SshTarget> change) => new() { Change = change };

    private static SshTarget Host(int number) =>
        new($"jump{number}.example", "someone") { KnownHosts = [] };

    /// <summary>The way over the hosts, the first one first.</summary>
    private static SshJump Way(params SshTarget[] hosts) =>
        new(hosts.Aggregate((before, next) => next with { Route = new SshJump(before) }));

    private sealed record MockRoute : SshRoute;
}
