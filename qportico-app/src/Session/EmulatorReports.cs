using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>
/// Receives what the emulator of a session reports, on the session's worker. Keys and answers go to
/// the program; the title and the bell wait for the UI thread.
/// </summary>
/// <param name="outgoing">Gives the way to the program, or null without a connection.</param>
/// <param name="announce">Tells the UI thread that something waits for it.</param>
internal sealed class EmulatorReports(Func<OutgoingData?> outgoing, Action announce)
    : ITerminalEmulatorEvents
{
    private string? _title;
    private int _bell;

    /// <summary>Returns a new title once, or null. Any thread can call it.</summary>
    internal string? TakeTitle() => Interlocked.Exchange(ref _title, null);

    /// <summary>Returns true once after the bell rang. Any thread can call it.</summary>
    internal bool TakeBell() => Interlocked.Exchange(ref _bell, 0) != 0;

    /// <inheritdoc/>
    public void Input(ReadOnlyMemory<byte> input) => outgoing()?.Send(input);

    /// <inheritdoc/>
    public void Reply(ReadOnlyMemory<byte> reply) => outgoing()?.Reply(reply);

    /// <inheritdoc/>
    public void Title(string title)
    {
        Volatile.Write(ref _title, title);
        announce();
    }

    /// <inheritdoc/>
    public void Bell()
    {
        Volatile.Write(ref _bell, 1);
        announce();
    }

    /// <inheritdoc/>
    /// <remarks>Refused: no profile can permit it yet.</remarks>
    public void CopyRequested(TerminalCopyRequest request) { }

    /// <inheritdoc/>
    /// <remarks>Not taken, so the output shows as text.</remarks>
    public void TransferOffered(TransferDirection direction) { }
}
