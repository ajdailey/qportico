using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.Ssh.Client.Channels;

/// <summary>A command without a terminal.</summary>
internal sealed class Command(SessionChannel session) : ISshCommand
{
    public ValueTask<(int Count, bool IsError)> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancel
    ) => session.ReadAsync(buffer, cancel);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel) =>
        session.WriteAsync(data, cancel);

    public void CloseInput() => session.CloseInput();

    public Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel) =>
        session.WaitForExitAsync(cancel);

    public ValueTask DisposeAsync()
    {
        session.Dispose();
        return ValueTask.CompletedTask;
    }
}
