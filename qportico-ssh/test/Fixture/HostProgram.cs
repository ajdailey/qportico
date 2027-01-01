using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Events;
using Microsoft.DevTunnels.Ssh.Messages;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// A program on a <see cref="ManagedHost"/>. A shell prints its terminal's type and size, prints
/// each new size, echoes its input, and ends with status 7 on the input <c>exit</c>. The commands:
/// <list type="table">
/// <item><term>print TEXT</term><description>prints it</description></item>
/// <item><term>env</term><description>prints the terminal and the variables it was given</description></item>
/// <item><term>both</term><description>prints "out", then "error" as error text</description></item>
/// <item><term>bytes N</term><description>prints N bytes that count up</description></item>
/// <item><term>cat</term><description>echoes its input until that ends</description></item>
/// <item><term>exit N</term><description>ends with that status</description></item>
/// <item><term>signal NAME</term><description>ends by a signal</description></item>
/// <item><term>vanish</term><description>ends without a status</description></item>
/// <item><term>wait</term><description>does nothing</description></item>
/// <item><term>hold</term><description>takes no input until <see cref="Release"/>, then prints the hash of all input at its end</description></item>
/// </list>
/// </summary>
internal sealed class HostProgram
{
    private readonly SshChannel _channel;
    private readonly bool _refuse;
    private readonly Lock _lock = new();
    private readonly List<byte> _held = [];
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private string _terminal = "";
    private string _variables = "";
    private bool _isShell;
    private bool _echoes;
    private bool _holds;
    private bool _keeps;

    internal HostProgram(SshChannel channel, bool refuse)
    {
        _channel = channel;
        _refuse = refuse;
        channel.Request += OnRequest;
        channel.DataReceived += (_, data) => OnData(data.ToArray());
        channel.Closed += (_, _) => _closed.TrySetResult();
    }

    /// <summary>Completes once the channel has closed.</summary>
    internal Task Closed => _closed.Task;

    /// <summary>The size of the screen in pixels as each request told it.</summary>
    internal ConcurrentQueue<(uint Width, uint Height)> Pixels { get; } = [];

    /// <summary>Lets a program that holds its input go on.</summary>
    internal void Release()
    {
        lock (_lock)
        {
            _holds = false;
            _channel.AdjustWindow((uint)_held.Count);
        }
    }

    private void OnRequest(object? sender, SshRequestEventArgs<ChannelRequestMessage> e)
    {
        e.IsAuthorized = !_refuse;
        if (_refuse)
        {
            return;
        }
        switch (e.RequestType)
        {
            case ChannelRequestTypes.Terminal:
                var terminal = e.Request.ConvertTo<TerminalMessage>();
                Pixels.Enqueue(terminal.Pixels);
                _terminal = $"{terminal.Term} {terminal.Columns}x{terminal.Rows}\n";
                break;
            case "env":
                var variable = e.Request.ConvertTo<VariableMessage>();
                _variables += $"{variable.Name}={variable.Value}\n";
                break;
            case "window-change":
                var size = e.Request.ConvertTo<WindowChangeMessage>();
                Pixels.Enqueue(size.Pixels);
                Print($"{size.Columns}x{size.Rows}\n");
                break;
            case ChannelRequestTypes.Shell:
                _isShell = _echoes = true;
                e.ResponseContinuation = _ => PrintAsync(_terminal);
                break;
            case ChannelRequestTypes.Command:
                var words = e.Request.ConvertTo<CommandRequestMessage>().Command!.Split(' ', 2);
                _echoes = words[0] == "cat";
                _holds = _keeps = words[0] == "hold";
                e.ResponseContinuation = _ => RunAsync(words[0], words[^1]);
                break;
        }
    }

    private async Task RunAsync(string name, string argument)
    {
        switch (name)
        {
            case "print":
                await PrintAsync(argument);
                await ExitAsync(0);
                break;
            case "env":
                await PrintAsync(_terminal + _variables);
                await ExitAsync(0);
                break;
            case "both":
                await PrintAsync("out");
                await _channel.RequestAsync(new ErrorTextMessage("error"));
                await ExitAsync(0);
                break;
            case "bytes":
                var bytes = new byte[int.Parse(argument, CultureInfo.InvariantCulture)];
                for (var i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = (byte)i;
                }
                // Not awaited: the server library waits for this method before it reads the
                // message that lets more data through.
                _ = SendAndExitAsync(bytes);
                break;
            case "exit":
                await ExitAsync(uint.Parse(argument, CultureInfo.InvariantCulture));
                break;
            case "signal":
                await _channel.CloseAsync(argument, errorMessage: "");
                break;
            case "vanish":
                await _channel.CloseAsync();
                break;
        }
    }

    private void OnData(byte[] data)
    {
        lock (_lock)
        {
            if (_keeps)
            {
                Keep(data);
                return;
            }
        }
        Echo(data);
    }

    private void Keep(byte[] data)
    {
        _held.AddRange(data);
        if (data.Length == 0)
        {
            _ = SendAndExitAsync(SHA256.HashData([.. _held]));
        }
        else if (!_holds)
        {
            _channel.AdjustWindow((uint)data.Length);
        }
    }

    private void Echo(byte[] data)
    {
        if (data.Length == 0)
        {
            _ = ExitAsync(0);
        }
        else if (_isShell && Encoding.UTF8.GetString(data) == "exit")
        {
            _ = ExitAsync(7);
        }
        else if (_echoes)
        {
            _channel.AdjustWindow((uint)data.Length);
            _ = _channel.SendAsync(data, CancellationToken.None);
        }
    }

    private async Task SendAndExitAsync(byte[] data)
    {
        await _channel.SendAsync(data, CancellationToken.None);
        await ExitAsync(0);
    }

    private void Print(string text) => _ = PrintAsync(text);

    private Task PrintAsync(string text) =>
        _channel.SendAsync(Encoding.UTF8.GetBytes(text), CancellationToken.None);

    private Task ExitAsync(uint status) => _channel.CloseAsync(status);
}
