using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Channels;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>The hosts behind the first one, which the agent needs to know for keys that are limited to a route.</summary>
public sealed class ForwardedRouteTests : IDisposable
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";

    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _host = TestKey.Ecdsa();

    public void Dispose()
    {
        _key.Dispose();
        _host.Dispose();
    }

    [Fact]
    public async Task The_agent_gets_ours_first_and_then_the_others_in_their_order()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        var second = AgentMessages.Bind(_host, SessionOf(1), isForwarded: true);
        var third = AgentMessages.Bind(_key, SessionOf(2));

        Assert.Equal(Taken, await scene.AskAsync(number, second));
        Assert.Equal(Taken, await scene.AskAsync(number, third));
        // The agent learns them with the next use only.
        Assert.Equal(0, agent.Connections);
        await scene.AskAsync(number, AgentMessages.List);
        await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]));

        var requests = agent.Requests.ToArray();
        // To list, to look the key up and to sign.
        Assert.Equal(3 * 4, requests.Length);
        foreach (var each in requests.Chunk(4))
        {
            Assert.Equal(scene.Channels.Host.SessionId, SessionIn(each[0]));
            Assert.Equal([second, third], each[1..3]);
        }
    }

    /// <summary>
    /// The <c>ssh</c> on the first host ignores the refusal and passes on what programs behind the next one ask. We
    /// would tell the agent that they are on the first host.
    /// </summary>
    [Theory]
    [InlineData("signature")]
    [InlineData("damaged")]
    [InlineData("rest")]
    [InlineData("name only")]
    [InlineData("name cut")]
    [InlineData("more name")]
    [InlineData("short RSA key")]
    [InlineData("SHA-1")]
    [InlineData("too many")]
    [InlineData("after a login")]
    [InlineData("our own")]
    public async Task After_a_host_that_does_not_count_the_channel_gets_nothing(string kind)
    {
        using var rsa = TestKey.Rsa();
        using var weak = TestKey.Rsa(1024);
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        var good = AgentMessages.Bind(_host);
        if (kind is "too many" or "after a login")
        {
            for (byte i = 0; i < (kind == "too many" ? ForwardedRoute.MostHosts : 1); i++)
            {
                Assert.Equal(
                    Taken,
                    await scene.AskAsync(
                        number,
                        AgentMessages.Bind(_host, SessionOf(i), isForwarded: kind == "too many")
                    )
                );
            }
        }
        var bind = kind switch
        {
            "signature" => AgentMessages.Bind(_host, signature: _key.Sign(_ecdsa, SessionOf(1))),
            "damaged" => good[..^3],
            "rest" => [.. good, 0],
            "name only" => good[..29],
            "name cut" => good[..15],
            "more name" => [27, .. Wired.Strings("session-bind@openssh.com\0"u8.ToArray())],
            "short RSA key" => AgentMessages.Bind(
                weak,
                signature: weak.Sign("rsa-sha2-512", AgentMessages.Session)
            ),
            "SHA-1" => AgentMessages.Bind(
                rsa,
                signature: rsa.Sign("ssh-rsa", AgentMessages.Session)
            ),
            "our own" => AgentMessages.Bind(_host, scene.Channels.Host.SessionId),
            _ => AgentMessages.Bind(_host, SessionOf(99), isForwarded: true),
        };

        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, bind));

        byte[][] later =
        [
            AgentMessages.List,
            AgentMessages.Sign(_key.Blob, AgentMessages.Login(_key.Blob)),
            // A good one cannot repair it: nobody knows which hosts are missing.
            AgentMessages.Bind(_host, SessionOf(50), isForwarded: true),
            AgentMessages.List,
        ];
        foreach (var request in later)
        {
            Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, request));
        }
        Assert.Equal(0, agent.Connections);
        Assert.Empty(scene.Questions.AgentUses);
        Assert.Single(scene.Channels.Log.Warnings);
        // Another program has its own route.
        Assert.Single(
            AgentMessages.Keys(await scene.AskAsync(await scene.OpenAsync(2), AgentMessages.List))
        );
    }

    /// <summary>A program behind the next host can use up the requests, and then come over a new channel.</summary>
    [Fact]
    public async Task A_host_named_when_no_request_is_left_loses_the_route_too()
    {
        var time = new ManualTime();
        await using var agent = Taking();
        await using var scene = await ForwardingScene.CreateAsync([agent], time: time);
        await scene.RunAsync();
        var busy = await scene.OpenAsync(1);
        var number = await scene.OpenAsync(2);
        for (var i = 0; i < ForwardedAgent.MostRequests; i++)
        {
            await scene.AskAsync(busy, AgentMessages.Sign([1], [1]));
        }
        var before = agent.Connections;

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Bind(_host, isForwarded: true))
        );
        time.Advance(ForwardedAgent.RequestPause * ForwardedAgent.MostRequests);

        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, AgentMessages.List));
        Assert.Equal(before, agent.Connections);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(busy, AgentMessages.List)));
    }

    /// <summary>The bind comes between a list and a signature, and each agent decides by itself.</summary>
    [Fact]
    public async Task Every_agent_learns_a_later_host_before_it_signs()
    {
        await using var first = Taking();
        await using var second = Taking();
        await using var scene = await ForwardingScene.StartAsync(first, second);
        var number = await scene.OpenAsync(1);
        await scene.AskAsync(number, AgentMessages.List);
        var bind = AgentMessages.Bind(_host, isForwarded: true);
        await scene.AskAsync(number, bind);
        first.Requests.Clear();
        second.Requests.Clear();

        await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]));

        // To look the key up, and at the first one to sign.
        Assert.Equal(2, first.Requests.Count(request => request.SequenceEqual(bind)));
        Assert.Equal(1, second.Requests.Count(request => request.SequenceEqual(bind)));
        Assert.Equal(6, first.Requests.Count);
        Assert.Equal(3, second.Requests.Count);
    }

    /// <summary>
    /// Root on the first host behind can log in to one the user trusts, which signs that connection, and call it
    /// one the agent was passed on to. The question must still have the host that asks.
    /// </summary>
    [Fact]
    public async Task The_question_names_every_host_the_agent_was_passed_on_to_in_order()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);

        await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]));
        await scene.AskAsync(number, AgentMessages.Bind(_key, SessionOf(1), isForwarded: true));
        await scene.AskAsync(number, AgentMessages.Bind(_host, SessionOf(2), isForwarded: true));
        // Where its login goes, not where it runs.
        await scene.AskAsync(number, AgentMessages.Bind(_key, SessionOf(3)));
        await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]));

        var uses = scene.Questions.AgentUses.ToArray();
        Assert.Equal(2, uses.Length);
        Assert.Empty(uses[0].Behind);
        Assert.Equal([NameOf(_key), NameOf(_host)], uses[1].Behind);
    }

    /// <summary>No program may use the agent then, so nobody knows whether the host counts. A later one must not
    /// repair it.</summary>
    [Fact]
    public async Task A_host_named_between_two_programs_loses_the_route_too()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.CreateAsync([agent]);
        var program = await scene.RunAsync();
        var number = await scene.OpenAsync(1);
        await program.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_000);

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Bind(_host, isForwarded: true))
        );
        await using var second = await scene.RunAsync();

        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, AgentMessages.List));
        Assert.Equal(0, agent.Connections);
    }

    /// <summary>Two programs can log in to two hosts at once.</summary>
    [Fact]
    public async Task Another_channel_has_a_route_of_its_own()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);
        var first = await scene.OpenAsync(1);
        var second = await scene.OpenAsync(2);
        Assert.Equal(Taken, await scene.AskAsync(first, AgentMessages.Bind(_host)));

        await scene.AskAsync(second, AgentMessages.List);
        await scene.AskAsync(second, AgentMessages.Sign(_key.Blob, AgentMessages.Login(_key.Blob)));

        Assert.All(
            agent.Requests.Where(request => request[0] == ScriptedAgent.Extension),
            request => Assert.Equal(scene.Channels.Host.SessionId, SessionIn(request))
        );
        Assert.Equal(
            new SshLoginSigning("root", null),
            Assert.Single(scene.Questions.AgentUses).Purpose
        );
    }

    [Fact]
    public async Task A_program_cannot_bind_our_own_connection_again()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(
                await scene.OpenAsync(1),
                AgentMessages.Bind(_host, scene.Channels.Host.SessionId)
            )
        );
    }

    /// <summary>It would judge by a shorter route than the program has told.</summary>
    [Fact]
    public async Task An_agent_that_refuses_a_host_behind_ours_gives_nothing()
    {
        var binds = 0;
        await using var agent = new ScriptedAgent(_key)
        {
            Answer = request =>
                Task.FromResult<byte[]?>(
                    request[0] == ScriptedAgent.Extension && Interlocked.Increment(ref binds) == 1
                        ? ScriptedAgent.Message(ScriptedAgent.Success)
                        : null
                ),
        };
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        await scene.AskAsync(number, AgentMessages.Bind(_host));

        Assert.Empty(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));

        Assert.Equal(2, binds);
        Assert.Single(scene.Channels.Log.Warnings);
    }

    /// <summary>The other agent holds the same key and judges by the whole route.</summary>
    [Fact]
    public async Task An_agent_that_refuses_a_host_does_not_sign_for_the_other()
    {
        await using var refusing = Taking();
        await using var other = Taking();
        await using var scene = await ForwardingScene.StartAsync(refusing, other);
        var number = await scene.OpenAsync(1);
        var bind = AgentMessages.Bind(_host);
        await scene.AskAsync(number, bind);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));
        // From here on it refuses the next host.
        refusing.Requests.Clear();
        other.Requests.Clear();
        refusing.Answer = request =>
            Task.FromResult<byte[]?>(
                request[0] == ScriptedAgent.Extension && !request.SequenceEqual(bind)
                    ? ScriptedAgent.Message(ScriptedAgent.Success)
                    : null
            );

        Assert.NotEqual(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]))
        );

        // Only the two hosts: no list and nothing to sign.
        Assert.All(refusing.Requests, request => Assert.Equal(ScriptedAgent.Extension, request[0]));
        Assert.Equal(2, other.Requests.Count(request => request.SequenceEqual(bind)));
    }

    /// <summary>One that knows no hosts has no limited keys. The first bind it took would be a wrong start.</summary>
    [Fact]
    public async Task An_agent_that_refuses_ours_gets_no_other()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        await scene.AskAsync(number, AgentMessages.Bind(_host));

        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));

        Assert.Equal(
            scene.Channels.Host.SessionId,
            SessionIn(
                Assert.Single(agent.Requests, request => request[0] == ScriptedAgent.Extension)
            )
        );
    }

    /// <summary>Any program can sign the identifier with a key of its own, so the name is a claim.</summary>
    [Fact]
    public async Task The_question_has_the_claimed_host_where_the_data_names_none()
    {
        await using var agent = Taking();
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        await scene.AskAsync(number, AgentMessages.Bind(_host));
        byte[][] logins =
        [
            AgentMessages.Login(_key.Blob),
            AgentMessages.Login(_key.Blob, session: SessionOf(9)),
            AgentMessages.Login(_key.Blob, host: _key.Blob),
        ];

        foreach (var login in logins)
        {
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, login));
        }

        Assert.Equal(
            [
                new SshLoginSigning("root", null) { ClaimedKey = NameOf(_host) },
                new SshLoginSigning("root", null),
                new SshLoginSigning("root", NameOf(_key)),
            ],
            scene.Questions.AgentUses.Select(use => use.Purpose)
        );
    }

    [Fact]
    public void A_signature_must_be_the_hosts_over_this_connection()
    {
        using var rsa = TestKey.Rsa();
        (string Name, byte[] Bind)[] wrong =
        [
            ("other key", Signed(_key.Sign(_ecdsa, AgentMessages.Session))),
            ("other connection", Signed(_host.Sign(_ecdsa, SessionOf(1)))),
            ("none", Signed([])),
            (
                "damaged key",
                [.. AgentMessages.Bind(_host).Select((each, i) => i == 40 ? (byte)0 : each)]
            ),
            (
                "SHA-1",
                AgentMessages.Bind(rsa, signature: rsa.Sign("ssh-rsa", AgentMessages.Session))
            ),
        ];

        Assert.All(wrong, each =>
        {
            var route = new ForwardedRoute(default);
            Assert.False(
                AgentRequest.Parse(each.Bind)!.Binding is { } binding && route.TryAdd(binding),
                each.Name
            );
            Assert.Empty(route.Hosts);
        });
        Assert.True(Add(new ForwardedRoute(default), AgentMessages.Bind(_host)));
        Assert.True(
            Add(
                new ForwardedRoute(default),
                AgentMessages.Bind(rsa, signature: rsa.Sign("rsa-sha2-256", AgentMessages.Session))
            )
        );

        byte[] Signed(byte[] signature) => AgentMessages.Bind(_host, signature: signature);
    }

    [Fact]
    public void A_route_has_a_bound()
    {
        var route = new ForwardedRoute(default);
        for (byte i = 0; i < ForwardedRoute.MostHosts; i++)
        {
            Assert.True(Add(route, AgentMessages.Bind(_host, SessionOf(i), isForwarded: true)));
        }

        Assert.False(Add(route, AgentMessages.Bind(_host, SessionOf(99), isForwarded: true)));
        Assert.Equal(ForwardedRoute.MostHosts, route.Hosts.Count());
    }

    /// <summary>The first one stands: a later one could put another name on it.</summary>
    [Fact]
    public void A_connection_is_bound_once()
    {
        var route = new ForwardedRoute(default);
        Assert.True(Add(route, AgentMessages.Bind(_host, isForwarded: true)));

        Assert.False(Add(route, AgentMessages.Bind(_key)));

        Assert.Equal(NameOf(_host), route.HostOf(AgentMessages.Session));
    }

    [Fact]
    public void Nothing_follows_a_login()
    {
        var route = new ForwardedRoute(default);
        Assert.True(Add(route, AgentMessages.Bind(_host)));

        Assert.False(Add(route, AgentMessages.Bind(_host, SessionOf(1))));
        Assert.Single(route.Hosts);
    }

    [Fact]
    public void A_certificate_of_a_host_stands_for_its_key()
    {
        using var authority = TestKey.Rsa();
        var route = new ForwardedRoute(default);
        var binding = AgentRequest.Parse(AgentMessages.Bind(_host))!.Binding!;

        Assert.True(
            route.TryAdd(binding with { HostKey = new MockCertificate(_host, authority).Build() })
        );
        Assert.Equal(NameOf(_host), route.HostOf(AgentMessages.Session));
    }

    private static byte[] Taken => [6];

    private static bool Add(ForwardedRoute route, byte[] bind) =>
        route.TryAdd(AgentRequest.Parse(bind)!.Binding!);

    private static byte[] SessionOf(byte number) => [.. Enumerable.Repeat(number, 31), 7];

    private static byte[] SessionIn(byte[] bind)
    {
        var reader = new WireReader(bind.AsSpan(1));
        reader.ReadName();
        reader.ReadString();
        return reader.ReadString().ToArray();
    }

    private static SshKeyName NameOf(TestKey key) => new(_ecdsa, PublicKey.FingerprintOf(key.Blob));

    /// <summary>An agent that knows binds, as OpenSSH's does.</summary>
    private ScriptedAgent Taking() =>
        new(_key)
        {
            Answer = request =>
                Task.FromResult<byte[]?>(
                    request[0] == ScriptedAgent.Extension
                        ? ScriptedAgent.Message(ScriptedAgent.Success)
                        : null
                ),
        };
}
