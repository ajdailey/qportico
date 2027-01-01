using System.Text;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Agent;

/// <summary>The messages of RFC 9987, and an agent that breaks its rules.</summary>
public sealed class AgentClientTests
{
    [Fact]
    public async Task It_lists_the_keys_and_signs_with_the_one_it_is_told()
    {
        using var first = TestKey.Ecdsa();
        using var second = TestKey.Rsa();
        await using var agent = new ScriptedAgent(first, second);
        using var client = await OpenAsync(agent);

        var keys = await client.ListAsync(CancellationToken.None);
        foreach (var name in (string[])["rsa-sha2-512", "rsa-sha2-256"])
        {
            Assert.NotNull(
                await client.SignAsync(
                    second.Blob,
                    name,
                    "data"u8.ToArray(),
                    CancellationToken.None
                )
            );
        }
        await client.SignAsync(first.Blob, "ecdsa-sha2-nistp256", default, CancellationToken.None);

        Assert.Equal([first.Blob, second.Blob], keys.Select(key => key.Blob.ToArray()));
        Assert.Equal([4u, 2u, 0u], agent.SignRequests.Select(request => request.Flags));
        Assert.Equal(
            [second.Blob, second.Blob, first.Blob],
            agent.SignRequests.Select(request => request.Key)
        );
    }

    [Theory]
    [InlineData(ScriptedAgent.Failure)]
    [InlineData(ScriptedAgent.Success)]
    [InlineData((byte)28)]
    public async Task It_names_the_session_and_goes_on_whatever_the_agent_says(byte answer)
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key)
        {
            Answer = request =>
                Task.FromResult(
                    request[0] == ScriptedAgent.Extension ? ScriptedAgent.Message(answer) : null
                ),
        };
        using var client = await OpenAsync(agent);

        await client.BindAsync(
            new byte[] { 1 },
            new byte[] { 2 },
            new byte[] { 3 },
            isForwarded: false,
            CancellationToken.None
        );
        var keys = await client.ListAsync(CancellationToken.None);

        Assert.Single(keys);
        Assert.Equal(
            [
                ScriptedAgent.Extension,
                .. Wired.Strings("session-bind@openssh.com"u8.ToArray(), [1], [2], [3]),
                // It is not forwarded.
                0,
            ],
            agent.Requests.First()
        );
    }

    [Fact]
    public async Task A_refused_signature_is_none_and_the_agent_stays_usable()
    {
        using var key = TestKey.Ecdsa();
        var refused = false;
        await using var agent = new ScriptedAgent(key)
        {
            Answer = _ =>
            {
                var first = !refused;
                refused = true;
                return Task.FromResult(first ? ScriptedAgent.Message(ScriptedAgent.Failure) : null);
            },
        };
        using var client = await OpenAsync(agent);

        Assert.Null(await SignAsync(client, key));
        Assert.NotNull(await SignAsync(client, key));
    }

    [Theory]
    [InlineData("too long")]
    [InlineData("negative")]
    [InlineData("empty")]
    [InlineData("other type")]
    [InlineData("too many")]
    [InlineData("more than it says")]
    [InlineData("rest")]
    [InlineData("half")]
    [InlineData("dies")]
    public async Task An_agent_that_breaks_the_rules_is_not_used_any_more(string kind)
    {
        await using var agent = new ScriptedAgent(Array.Empty<TestKey>())
        {
            Answer = _ =>
                Task.FromResult<byte[]?>(
                    kind switch
                    {
                        "too long" => ScriptedAgent.Length((256 * 1024) + 1),
                        "negative" => ScriptedAgent.Length(-1),
                        "empty" => ScriptedAgent.Length(0),
                        "other type" => ScriptedAgent.Message(
                            ScriptedAgent.SignResponse,
                            [0, 0, 0, 0]
                        ),
                        "too many" => ScriptedAgent.Message(
                            ScriptedAgent.Keys,
                            [
                                .. ScriptedAgent.Length(257),
                                .. Enumerable.Range(0, 257).SelectMany(_ => Wired.Strings([1], [])),
                            ]
                        ),
                        "more than it says" => ScriptedAgent.Message(
                            ScriptedAgent.Keys,
                            [.. ScriptedAgent.Length(2), .. Wired.Strings([1], [])]
                        ),
                        "rest" => ScriptedAgent.Message(ScriptedAgent.Keys, [0, 0, 0, 0, 9]),
                        "half" => [0, 0, 0, 9, ScriptedAgent.Keys],
                        _ => [],
                    }
                ),
        };
        using var client = await OpenAsync(agent);
        var listing = client.ListAsync(CancellationToken.None);
        if (kind == "half")
        {
            // Once the request has arrived its half answer is on its way, and then the agent dies.
            while (agent.Requests.IsEmpty)
            {
                await Task.Yield();
            }
            await agent.DisposeAsync();
        }

        await Assert.ThrowsAnyAsync<IOException>(() => listing.Bounded());

        await Assert.ThrowsAsync<IOException>(() =>
            client.ListAsync(CancellationToken.None).Bounded()
        );
        Assert.Single(agent.Requests);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 120)]
    public async Task A_slow_agent_is_given_up(bool signs, int seconds)
    {
        var time = new ManualTime();
        using var key = TestKey.Ecdsa();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var agent = new ScriptedAgent(key);
        agent.Answer = async _ =>
        {
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, agent.Released);
            return null;
        };
        using var client = await AgentClient.OpenAsync(agent, time, CancellationToken.None);
#pragma warning disable CA2025 // The test awaits it.
        Task working = signs ? SignAsync(client, key) : client.ListAsync(CancellationToken.None);
#pragma warning restore CA2025
        await asked.Task.Bounded();

        time.Advance(TimeSpan.FromSeconds(seconds - 1));
        Assert.False(working.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<IOException>(() => working.Bounded());
    }

    [Fact]
    public async Task An_agent_that_does_not_take_the_connection_is_given_up()
    {
        var time = new ManualTime();
        var opening = AgentClient.OpenAsync(new SilentAgent(), time, CancellationToken.None);

        time.Advance(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAsync<IOException>(() => opening.Bounded());
    }

    [Fact]
    public async Task A_cancel_is_no_failure_of_the_agent()
    {
        using var cancel = new CancellationTokenSource();
        var opening = AgentClient.OpenAsync(new SilentAgent(), TimeProvider.System, cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.Bounded());
    }

    private static Task<AgentClient> OpenAsync(ScriptedAgent agent) =>
        AgentClient.OpenAsync(agent, TimeProvider.System, CancellationToken.None);

    private static Task<byte[]?> SignAsync(AgentClient client, TestKey key) =>
        client.SignAsync(
            key.Blob,
            "ecdsa-sha2-nistp256",
            Encoding.ASCII.GetBytes("data"),
            CancellationToken.None
        );

    private sealed class SilentAgent : IAgentEndpoint
    {
        public string Name => "silent";

        public async Task<Stream> OpenAsync(CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return Stream.Null;
        }
    }
}
