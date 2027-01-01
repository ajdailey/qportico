using QPortico.Core.Terminal;

namespace QPortico.Ssh.Client.Channels;

/// <summary>A shell in a terminal. Error text is output like any other there.</summary>
internal sealed class Shell(SessionChannel session) : ITerminalChannel
{
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel) =>
        (await session.ReadAsync(buffer, cancel).ConfigureAwait(false)).Count;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel) =>
        session.WriteAsync(data, cancel);

    public void Resize(TerminalSize size) => session.Resize(size, default);

    public void Resize(TerminalSize size, CellPixels cell) => session.Resize(size, cell);

    public Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel) =>
        session.WaitForExitAsync(cancel);

    public ValueTask DisposeAsync()
    {
        session.Dispose();
        return ValueTask.CompletedTask;
    }
}
