using System.Buffers.Binary;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>Damaged messages of a host and of an agent.</summary>
public sealed class ForwardedAgentFuzzTests : IDisposable
{
    /// <summary>A case is a connection to an agent or a run of the filter.</summary>
    private static readonly int _cases = Math.Max(1, Mutator.Cases / 50);

    private readonly TestKey _key = TestKey.Ecdsa();

    public void Dispose() => _key.Dispose();

    /// <summary>Data that is explained as something fits it to the last byte.</summary>
    [Fact]
    public void No_data_of_a_host_breaks_the_explanation()
    {
        var mutator = new Mutator(
            Mutator.Seed,
            [
                AgentMessages.Login(_key.Blob),
                AgentMessages.Login(_key.Blob, host: _key.Blob),
                AgentMessages.File(),
            ]
        );
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var data = mutator.Next();
            if (Explain(data) is not SshUnknownSigning)
            {
                Assert.IsType<SshUnknownSigning>(Explain([.. data, 0]));
                Assert.IsType<SshUnknownSigning>(Explain(data[..^1]));
            }
        }
    }

    /// <summary>
    /// Whatever the host sends, the agent sees only the three requests we make, and signs only what the user was
    /// asked about.
    /// </summary>
    [Fact]
    public async Task No_request_of_a_host_gets_past_the_filter()
    {
        await using var agent = new ScriptedAgent(_key);
        var questions = new Questions { Allow = (_, _) => Task.FromResult(true) };
        await using var open = await OpenLink.CreateAsync();
        using var permission = new AgentPermission(questions, TimeProvider.System, new TestLog());
        var filter = new AgentFilter(
            Keys(open, agent),
            permission,
            new HostAllowance(int.MaxValue, TimeSpan.FromSeconds(1), TimeProvider.System),
            () => true
        );
        var mutator = new Mutator(
            Mutator.Seed,
            [
                AgentMessages.Framed(AgentMessages.List),
                AgentMessages.Framed(AgentMessages.Sign(_key.Blob, AgentMessages.File())),
                AgentMessages.Framed(AgentMessages.Sign(_key.Blob, AgentMessages.Login(_key.Blob))),
                AgentMessages.Framed([27, .. Wired.Strings("query"u8.ToArray())]),
                AgentMessages.Framed(AgentMessages.Bind(_key)),
            ]
        );
        for (var i = 0; i < _cases; i++)
        {
            var (near, far) = DuplexStream.Create();
            await using var _ = near;
            await far.WriteAsync(mutator.Next(), CancellationToken.None);
            await far.DisposeAsync();
            try
            {
                await filter.ServeAsync(near, CancellationToken.None).Bounded();
            }
            catch (Exception e) when (e is IOException or ProtocolException)
            {
                // Cut off, or a length over the bound.
            }
        }

        Assert.All(agent.Requests, request =>
            Assert.Contains(
                request[0],
                new[] { ScriptedAgent.Extension, ScriptedAgent.ListKeys, ScriptedAgent.SignRequest }
            )
        );
        Assert.Equal(questions.AgentUses.Count, agent.SignRequests.Count);
        Assert.NotEmpty(agent.SignRequests);
    }

    [Fact]
    public async Task No_answer_of_an_agent_breaks_the_filter()
    {
        var samples = new[]
        {
            ScriptedAgent.Message(
                ScriptedAgent.Keys,
                ScriptedAgent.Length(1),
                Wired.Strings(_key.Blob, "mock"u8.ToArray())
            ),
            ScriptedAgent.Message(
                ScriptedAgent.SignResponse,
                Wired.Strings(_key.Sign("ecdsa-sha2-nistp256", [1]))
            ),
        };
        var mutator = new Mutator(Mutator.Seed, samples);
        await using var good = new ScriptedAgent(_key);
        await using var open = await OpenLink.CreateAsync();
        var held = Assert.Single(
            await Keys(open, good).ListAsync(new ForwardedRoute(default), CancellationToken.None)
        );
        var signed = 0;
        for (var i = 0; i < _cases; i++)
        {
            // The rest of a message that says it is longer never comes, so the agent hangs up behind it.
            await using var agent = new OneAnswerAgent(mutator.Next());
            var keys = Keys(open, agent);
            await keys.ListAsync(new ForwardedRoute(default), CancellationToken.None).Bounded();
            var signature = await keys.SignAsync(
                    held with
                    {
                        Agent = agent,
                    },
                    "ecdsa-sha2-nistp256",
                    new byte[] { 1 },
                    new ForwardedRoute(default),
                    CancellationToken.None
                )
                .Bounded();
            signed += signature is null ? 0 : 1;
        }
        // A change of the comment or of nothing leaves some whole; most are not.
        Assert.InRange(signed, 0, _cases / 2);
    }

    /// <summary>What a program binds is taken only whole and signed, and never more than fits.</summary>
    [Fact]
    public void No_damaged_bind_of_a_host_counts()
    {
        var whole = AgentMessages.Bind(_key);
        var mutator = new Mutator(Mutator.Seed, [whole]);
        var taken = 0;
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var message = mutator.Next();
            var route = new ForwardedRoute(default);
            if (AgentRequest.Parse(message)?.Binding is { } binding && route.TryAdd(binding))
            {
                // Only the last byte, whether the agent goes on, is not under the signature.
                Assert.Equal(whole[..^1], message[..^1]);
                taken++;
            }
        }
        Assert.InRange(taken, 0, Mutator.Cases / 2);
    }

    private SshSigningPurpose Explain(byte[] data) =>
        SignedData.Explain(data, _key.Blob, new ForwardedRoute(default));

    private static ForwardedKeys Keys(OpenLink open, IAgentEndpoint agent) =>
        new(
            new SshAgentForwarding(),
            () => [agent],
            open.Exchange,
            OsTraits.Current,
            TimeProvider.System,
            new TestLog()
        );

    /// <summary>Takes the first request, gives one answer to the second, and hangs up.</summary>
    private sealed class OneAnswerAgent(byte[] answer) : IAgentEndpoint, IAsyncDisposable
    {
        private readonly List<DuplexStream> _streams = [];

        public string Name => "mock agent";

        public async Task<Stream> OpenAsync(CancellationToken cancel)
        {
            var (near, far) = DuplexStream.Create();
            _streams.Add(near);
            var refusal = new byte[sizeof(uint) + 1];
            BinaryPrimitives.WriteInt32BigEndian(refusal, 1);
            refusal[^1] = ScriptedAgent.Failure;
            await far.WriteAsync(refusal, cancel);
            await far.WriteAsync(answer, cancel);
            await far.DisposeAsync();
            return near;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var stream in _streams)
            {
                await stream.DisposeAsync();
            }
        }
    }
}
