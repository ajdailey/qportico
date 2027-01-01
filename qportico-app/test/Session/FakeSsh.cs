using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Threading.Channels;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>A connector whose logins the test scripts.</summary>
internal sealed class FakeSsh : ISshConnector
{
    internal const string Hybrid = "mlkem768x25519-sha256";

    internal static readonly SshHostKey HostKey = new("host", 22, "ssh-ed25519", "SHA256:abc");

    private readonly BlockingCollection<FakeConnection> _connections = [];

    /// <summary>What an attempt does before it returns the connection.</summary>
    internal Func<ISshQuestions, CancellationToken, Task> Login { get; set; } =
        (_, _) => Task.CompletedTask;

    /// <summary>What happens before a tunnel is open; it gets the tunnel as text.</summary>
    internal Func<string, CancellationToken, Task> OpenTunnel { get; set; } =
        (_, _) => Task.CompletedTask;

    internal string KeyExchange { get; set; } = Hybrid;

    /// <summary>Holds up the start of a shell, after it got its size, while not completed.</summary>
    internal Task ShellStart { get; set; } = Task.CompletedTask;

    internal SshTarget? Target { get; private set; }

    /// <summary>Asks the user, also after the login.</summary>
    internal ISshQuestions Questions { get; private set; } = null!;

    /// <summary>The certificate of the host; null for a plain key.</summary>
    internal SshHostCertificate? Certificate { get; set; }

    public async Task<ISshConnection> ConnectAsync(
        SshTarget target,
        ISshQuestions questions,
        CancellationToken cancel
    )
    {
        Target = target;
        Questions = questions;
        await Login(questions, cancel);
        var connection = new FakeConnection(
            new SshProtection(KeyExchange, "aes", HostKey) { Certificate = Certificate },
            ShellStart,
            OpenTunnel
        );
        _connections.Add(connection, cancel);
        return connection;
    }

    /// <summary>Waits for the next connection.</summary>
    internal FakeConnection NextConnection()
    {
        Assert.True(_connections.TryTake(out var connection, TestSettings.Bound), "No connection");
        return connection;
    }
}

/// <summary>A tunnel that carries nothing.</summary>
internal sealed class FakeTunnel(IReadOnlyList<EndPoint> listening) : ISshTunnel
{
    internal bool IsDisposed { get; private set; }

    public IReadOnlyList<EndPoint> Listening => listening;

    public CancellationToken Stopped => CancellationToken.None;

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeConnection(
    SshProtection protection,
    Task shellStart,
    Func<string, CancellationToken, Task> openTunnel
) : ISshConnection
{
    private readonly TaskCompletionSource<FakeShell> _shell = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    internal TaskCompletionSource Disposed { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<FakeShell> Shell => _shell.Task.WaitAsync(TestSettings.Bound);

    public SshProtection Protection => protection;

    public CancellationToken Closed => CancellationToken.None;

    public Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CancellationToken cancel
    ) => throw new NotSupportedException();

    public async Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CellPixels cell,
        CancellationToken cancel
    )
    {
        var shell = new FakeShell(size, cell);
        _shell.SetResult(shell);
        await shellStart.WaitAsync(cancel);
        return shell;
    }

    public Task<ISshCommand> StartCommandAsync(string command, CancellationToken cancel) =>
        throw new NotSupportedException();

    /// <summary>The tunnels that were asked for, as text.</summary>
    internal ConcurrentQueue<string> Asked { get; } = [];

    /// <summary>Those that opened.</summary>
    internal ConcurrentQueue<FakeTunnel> Tunnels { get; } = [];

    public Task<ISshTunnel> OpenLocalTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    ) =>
        OpenAsync(
            $"local {listen.Host}:{listen.Port} {target.Host}:{target.Port}",
            Here(listen),
            cancel
        );

    public Task<ISshTunnel> OpenRemoteTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    ) =>
        OpenAsync(
            $"remote {listen.Host}:{listen.Port} {target.Host}:{target.Port}",
            [new DnsEndPoint(listen.Host, listen.Port == 0 ? 40_000 : listen.Port)],
            cancel
        );

    public Task<ISshTunnel> OpenProxyTunnelAsync(DnsEndPoint listen, CancellationToken cancel) =>
        OpenAsync($"proxy {listen.Host}:{listen.Port}", Here(listen), cancel);

    /// <summary>Where a host stands on this computer. Its names are <c>lan</c>, <c>here</c> and <c>both</c>.</summary>
    private static EndPoint[] Here(DnsEndPoint listen)
    {
        string[] addresses = listen.Host switch
        {
            SshListen.Local => ["127.0.0.1", "::1"],
            SshListen.Every => ["0.0.0.0", "::"],
            "lan" => ["192.0.2.1", "2001:db8::1"],
            "here" => ["127.0.0.1", "127.0.1.1"],
            "both" => ["127.0.0.1", "192.0.2.1"],
            var address => [address],
        };
        return [.. addresses.Select(each => new IPEndPoint(IPAddress.Parse(each), listen.Port))];
    }

    private async Task<ISshTunnel> OpenAsync(
        string text,
        IReadOnlyList<EndPoint> listen,
        CancellationToken cancel
    )
    {
        Asked.Enqueue(text);
        await openTunnel(text, cancel);
        var tunnel = new FakeTunnel(listen);
        Tunnels.Enqueue(tunnel);
        return tunnel;
    }

    public ValueTask DisposeAsync()
    {
        Disposed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A shell whose output the test sends.</summary>
internal sealed class FakeShell(TerminalSize size, CellPixels cell) : ITerminalChannel
{
    private readonly Channel<byte[]> _output = Channel.CreateUnbounded<byte[]>();
    private readonly BlockingCollection<(TerminalSize Cells, CellPixels Cell)> _sizes = [];
    private readonly TaskCompletionSource<ProgramExit?> _exit = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly Lock _lock = new();
    private readonly StringBuilder _input = new();
    private byte[] _rest = [];
    private long _read;

    /// <summary>The size it started with.</summary>
    internal TerminalSize Size => size;

    /// <summary>The size of a cell it started with.</summary>
    internal CellPixels Cell => cell;

    /// <summary>Holds up <see cref="WriteAsync"/> while not completed.</summary>
    internal Task Reads { get; set; } = Task.CompletedTask;

    internal TaskCompletionSource WriteStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal TaskCompletionSource Disposed { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal long BytesRead => Interlocked.Read(ref _read);

    internal string Input
    {
        get
        {
            lock (_lock)
            {
                return _input.ToString();
            }
        }
    }

    internal void Send(string text) => Send(Encoding.UTF8.GetBytes(text));

    internal void Send(byte[] data) => Assert.True(_output.Writer.TryWrite(data));

    internal void End(ProgramExit? exit)
    {
        _exit.SetResult(exit);
        _output.Writer.Complete();
    }

    internal void Lose(IOException? reason = null) =>
        _output.Writer.Complete(reason ?? new IOException("lost"));

    internal (TerminalSize Cells, CellPixels Cell) NextSize()
    {
        Assert.True(_sizes.TryTake(out var next, TestSettings.Bound), "No new size");
        return next;
    }

    internal int WaitingSizes => _sizes.Count;

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel)
    {
        if (_rest.Length == 0)
        {
            try
            {
                _rest = await _output.Reader.ReadAsync(cancel);
            }
            catch (ChannelClosedException e)
            {
                return e.InnerException is null ? 0
                    : e.InnerException is SshException ? throw e.InnerException
                    : throw new IOException("lost", e);
            }
        }
        var count = Math.Min(buffer.Length, _rest.Length);
        _rest.AsMemory(0, count).CopyTo(buffer);
        _rest = _rest[count..];
        Interlocked.Add(ref _read, count);
        return count;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel)
    {
        WriteStarted.TrySetResult();
        await Reads.WaitAsync(cancel);
        lock (_lock)
        {
            _input.Append(Encoding.UTF8.GetString(data.Span));
        }
    }

    public void Resize(TerminalSize size) => throw new NotSupportedException();

    public void Resize(TerminalSize size, CellPixels cell) => _sizes.Add((size, cell));

    public Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel) =>
        _exit.Task.WaitAsync(cancel);

    public ValueTask DisposeAsync()
    {
        Disposed.TrySetResult();
        return ValueTask.CompletedTask;
    }
}
