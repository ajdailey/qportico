using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// A host that returns what it receives on every channel, and answers the end of the input with
/// <see cref="EchoServer.Goodbye"/>. It takes more input only once the client has taken the answer, and fails when
/// the client sends more than that. One flow does all of it, so its count of a window cannot go wrong.
/// </summary>
/// <param name="scene">The connection. Nothing else may read the client's messages.</param>
internal sealed class HostEcho(ChannelScene scene)
{
    /// <summary>The input a channel takes ahead of its answer.</summary>
    internal const int Window = 256 * 1024;

    private const int _most = 32 * 1024;

    private readonly Dictionary<uint, Line> _lines = [];
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<byte[]>> _sent = [];

    /// <summary>Connects to the client as to a remote tunnel and sends data, and then the end.</summary>
    /// <returns>What comes back until the client's end.</returns>
    internal async Task<byte[]> SendAsync(uint sender, byte[] data)
    {
        var received = _sent[sender] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _lines[sender] = new Line(0, 0, data);
        await HostTunnel.ConnectAsync(scene, sender);
        return await received.Task;
    }

    /// <summary>Serves until the client has gone.</summary>
    internal async Task RunAsync()
    {
        while (true)
        {
            byte[] message;
            try
            {
                message = await scene.Host.ReadAnyAsync();
            }
            catch (IOException)
            {
                // The client has gone. A test that still waits for data fails by itself.
                return;
            }
            if (message[0] == MessageType.Disconnect)
            {
                return;
            }
            await TakeAsync(message);
        }
    }

    private async Task TakeAsync(byte[] message)
    {
        switch (message[0])
        {
            case MessageType.ChannelOpen:
                var open = ChannelOpen.Parse(message);
                var host = open.Sender + ChannelScene.Offset;
                _lines.Add(host, new Line(open.Sender, open.Window, null));
                await scene.ConfirmAsync(open.Sender, Window, _most);
                break;
            case MessageType.ChannelOpenConfirmation:
                var confirmed = ChannelOpenConfirmation.Parse(message);
                var opened = _lines[confirmed.Recipient];
                (opened.Client, opened.Room) = (confirmed.Sender, confirmed.Window);
                await PumpAsync(opened);
                break;
            case MessageType.ChannelRequest:
                await scene.SendAsync(
                    MessageType.ChannelSuccess,
                    _lines[ChannelRequest.Parse(message).Recipient].Client
                );
                break;
            case MessageType.WindowAdjust:
                var grant = WindowAdjust.Parse(message);
                var granted = _lines[grant.Recipient];
                granted.Room += grant.Bytes;
                await PumpAsync(granted);
                break;
            case MessageType.ChannelData:
                TakeData(message, out var line);
                await PumpAsync(line);
                break;
            case MessageType.ChannelEof:
                var ended = _lines[ChannelSignal.Parse(message, MessageType.ChannelEof)];
                ended.Add(ended.Sends ? [] : Encoding.ASCII.GetBytes(EchoServer.Goodbye));
                ended.InputEnded = true;
                await PumpAsync(ended);
                break;
            case MessageType.ChannelClose:
                var number = ChannelSignal.Parse(message, MessageType.ChannelClose);
                _lines.Remove(number, out var closed);
                if (!closed!.Closed)
                {
                    await scene.SendAsync(MessageType.ChannelClose, closed.Client);
                }
                if (closed.Sends)
                {
                    _sent[number].SetResult([.. closed.Received]);
                }
                break;
            default:
                Assert.Fail($"The client sends a message of type {message[0]}.");
                break;
        }
    }

    private void TakeData(byte[] message, out Line line)
    {
        var data = ChannelData.Parse(message);
        line = _lines[data.Recipient];
        line.Left -= data.Data.Length;
        Assert.True(line.Left >= 0, "The client sends more data than the window allows.");
        if (line.Sends)
        {
            line.Received.AddRange(data.Data);
            line.Answered += data.Data.Length;
        }
        else
        {
            line.Add(data.Data);
        }
    }

    /// <summary>Sends what the client takes, then what that allows: more input, or the end.</summary>
    private async Task PumpAsync(Line line)
    {
        while (line.Next(_most) is { } part)
        {
            await scene.SendDataAsync(line.Client, part);
        }
        if (line.Answered >= Window / 2 && !line.InputEnded)
        {
            await scene.GrantAsync(line.Client, (uint)line.Answered);
            (line.Left, line.Answered) = (line.Left + line.Answered, 0);
        }
        if (!line.OutputEnded && line.Waiting == 0 && (line.InputEnded || line.Sends))
        {
            line.OutputEnded = true;
            await scene.SendAsync(MessageType.ChannelEof, line.Client);
        }
        if (line is { OutputEnded: true, InputEnded: true, Closed: false })
        {
            line.Closed = true;
            await scene.SendAsync(MessageType.ChannelClose, line.Client);
        }
    }

    /// <summary>One channel.</summary>
    /// <param name="client">The client's number of it.</param>
    /// <param name="room">What the client takes.</param>
    /// <param name="data">What the host sends; null when it returns its input.</param>
    private sealed class Line(uint client, long room, byte[]? data)
    {
        private readonly ArrayBufferWriter<byte> _output = new();
        private int _at;

        internal bool Sends => data is not null;

        internal uint Client { get; set; } = client;

        internal long Room { get; set; } = room;

        /// <summary>The input the client may still send.</summary>
        internal int Left { get; set; } = data is null ? Window : HostTunnel.Window;

        /// <summary>The input that is done with since the last grant.</summary>
        internal int Answered { get; set; }

        internal List<byte> Received { get; } = [];

        internal bool InputEnded { get; set; }

        internal bool OutputEnded { get; set; }

        internal bool Closed { get; set; }

        internal int Waiting => (data?.Length ?? _output.WrittenCount) - _at;

        internal void Add(ReadOnlySpan<byte> more) => _output.Write(more);

        /// <summary>The next packet; null when nothing waits or the client takes none.</summary>
        internal byte[]? Next(int most)
        {
            var count = (int)Math.Min(Math.Min(Waiting, most), Room);
            if (count == 0)
            {
                return null;
            }
            var all = data ?? _output.WrittenSpan;
            var part = all.Slice(_at, count).ToArray();
            (_at, Room) = (_at + count, Room - count);
            Answered += Sends ? 0 : count;
            return part;
        }
    }
}
