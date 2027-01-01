using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// What the owner learns after a write. Whatever the output repeats is reported once, with its last
/// value, so that a program cannot flood the receiver.
/// </summary>
internal sealed class WriteReport
{
    /// <summary>The title.</summary>
    internal TitleHistory Titles { get; } = new();

    /// <summary>The requests to write the clipboard.</summary>
    internal CopyRequest Copies { get; } = new();

    /// <summary>The start of a file transfer. It also ends the write.</summary>
    internal TransferDetector Transfers { get; } = new();

    /// <summary>True when the bell rang.</summary>
    internal bool Bell { get; set; }

    /// <summary>Reports what is new.</summary>
    /// <param name="events">The receiver.</param>
    internal void Raise(ITerminalEmulatorEvents events)
    {
        if (Titles.TakeChange())
        {
            events.Title(Titles.Current);
        }
        if (Bell)
        {
            Bell = false;
            events.Bell();
        }
        if (Copies.Take() is { } text)
        {
            events.CopyRequested(new TerminalCopyRequest(text));
        }
        if (Transfers.Take() is { } direction)
        {
            events.TransferOffered(direction);
        }
    }
}
