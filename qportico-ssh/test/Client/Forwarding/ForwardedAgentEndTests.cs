using System.Buffers.Binary;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Channels;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>What happens to a use of the agent when something around it ends.</summary>
public sealed class ForwardedAgentEndTests : IDisposable
{
    private readonly TestKey _key = TestKey.Ecdsa();

    public void Dispose() => _key.Dispose();

    /// <summary>The channel of the shell and those of other programs go on.</summary>
    [Fact]
    public async Task An_agent_that_does_not_answer_holds_up_nothing_else()
    {
        await using var agent = new ScriptedAgent(_key);
        agent.Answer = async _ =>
        {
            await Task.Delay(Timeout.Infinite, agent.Released);
            return null;
        };
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        await scene.SendAsync(number, AgentMessages.List);
        await Wait.Until(() => !agent.Requests.IsEmpty);

        var other = await scene.OpenAsync(2);
        Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(other, [19]));
        await scene.RunAsync();
        // The end of the connection does not wait for it.
        await scene.Channels.Connection.DisposeAsync().AsTask().Bounded();
    }

    /// <summary>A program such as <c>ssh-add -L | head</c> need not wait with its end for the answer.</summary>
    [Fact]
    public async Task A_program_that_ends_its_input_at_once_gets_the_whole_answer()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1, window: 1);

        await scene.SendAsync(number, AgentMessages.List);
        await scene.Channels.SendAsync(MessageType.ChannelEof, number);

        var answer = new List<byte>();
        while (
            answer.Count < sizeof(uint)
            || answer.Count - sizeof(uint) < BinaryPrimitives.ReadUInt32BigEndian([.. answer])
        )
        {
            answer.Add(Assert.Single(await scene.Channels.ReadDataAsync(number)));
            await scene.Channels.GrantAsync(number, 1);
        }
        Assert.Equal(_key.Blob, Assert.Single(AgentMessages.Keys([.. answer.Skip(4)])).Blob);
    }

    [Fact]
    public async Task Its_end_waits_for_each_program_that_is_connected()
    {
        await using var open = await OpenLink.CreateAsync();
        await using var workers = new TestWorkers(new TestLog());
        var channels = new ChannelTable(new SendLoop(open.Link));
        var channel = channels.Ask(
            new ChannelOpen
            {
                Type = ForwardedAgent.ChannelType,
                Sender = 5,
                Window = 1,
                MaximumPacket = 1,
            },
            ForwardedAgent.Window,
            null
        )!;
        var forwarded = new ForwardedAgent(
            new SshAgentForwarding(),
            new AgentAccess(new Questions()) { FindAgents = () => [] },
            open.Exchange,
            workers.Workers,
            new TestLog(),
            TimeProvider.System
        );
        forwarded.Serve(channel);

        var disposing = forwarded.DisposeAsync().AsTask();

        Assert.False(disposing.IsCompleted);
        channels.End(new SshException(SshFailure.ConnectionLost, "mock"));
        await disposing.Bounded();
    }

    /// <summary>Nothing of a connection uses the agent once it is disposed.</summary>
    [Fact]
    public async Task The_end_of_the_connection_waits_until_the_agent_is_closed()
    {
        using var agent = new SlowlyClosedAgent();
        await using var scene = await ForwardingScene.StartAsync(agent);
        await scene.SendAsync(await scene.OpenAsync(1), AgentMessages.List);
        await agent.Asked.Bounded();

        var disposing = scene.Channels.Connection.DisposeAsync().AsTask();
        await agent.Closing.Bounded();
        await scene.Channels.Host.ReadToEndAsync();

        Assert.False(disposing.IsCompleted);
        agent.Release();
        await disposing.Bounded();
    }

    [Theory]
    [InlineData("channel")]
    [InlineData("host")]
    [InlineData("client")]
    public async Task A_question_goes_with_the_program_behind_it(string end)
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scene.Questions.Allow = async (use, cancel) =>
        {
            asked.SetResult();
            await using var end = cancel.Register(gone.SetResult);
            await Task.Delay(Timeout.Infinite, cancel);
            return true;
        };
        var number = await scene.OpenAsync(1);
        await scene.SendAsync(number, AgentMessages.Sign(_key.Blob, [1]));
        await asked.Task.Bounded();

        await (
            end switch
            {
                "channel" => scene.Channels.SendAsync(MessageType.ChannelClose, number),
                "host" => HangUpAsync(scene),
                _ => scene.Channels.Connection.DisposeAsync().AsTask(),
            }
        ).Bounded();

        await gone.Task.Bounded();
        Assert.Empty(agent.SignRequests);
    }

    [Fact]
    public async Task A_yes_after_the_end_of_the_program_signs_nothing()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync([agent]);
        var program = await scene.RunAsync();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        scene.Questions.Allow = (_, _) =>
        {
            asked.SetResult();
            return answer.Task;
        };
        var number = await scene.OpenAsync(1);
        await scene.SendAsync(number, AgentMessages.Sign(_key.Blob, [1]));
        await asked.Task.Bounded();
        await program.DisposeAsync();
        await HostTunnel.ReadSignalAsync(scene.Channels, MessageType.ChannelClose, 1_000);

        answer.SetResult(true);

        Assert.Equal(AgentMessages.Refusal, await scene.ReadAsync(number));
        Assert.Empty(agent.SignRequests);
    }

    [Fact]
    public async Task Forwarding_needs_someone_to_ask() =>
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
        {
            await using var scene = await ChannelScene.CreateAsync(
                ChannelScene.Target with
                {
                    AgentForwarding = new SshAgentForwarding(),
                }
            );
        });

    private static Task HangUpAsync(ForwardingScene scene)
    {
        scene.Channels.Host.HangUp();
        return Task.CompletedTask;
    }

    /// <summary>Never answers, and closes its stream only when the test says so.</summary>
    private sealed class SlowlyClosedAgent : Stream, IAgentEndpoint
    {
        private readonly TaskCompletionSource _asked = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly TaskCompletionSource _closing = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly ManualResetEventSlim _release = new();

        internal Task Asked => _asked.Task;

        internal Task Closing => _closing.Task;

        public string Name => "slow";

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        internal void Release() => _release.Set();

        public Task<Stream> OpenAsync(CancellationToken cancel) => Task.FromResult<Stream>(this);

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            _asked.TrySetResult();
            // The one who cancels must not run what follows, which waits.
            var end = new TaskCompletionSource<int>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            await using var canceled = cancellationToken.Register(() =>
                end.TrySetCanceled(cancellationToken)
            );
            return await end.Task;
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => default;

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (_closing.TrySetResult())
            {
                _release.Wait(TestSettings.Bound);
                _release.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
