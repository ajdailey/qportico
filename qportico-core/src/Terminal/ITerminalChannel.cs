namespace QPortico.Core.Terminal;

/// <summary>
/// The far end of a terminal: a remote shell, a local shell or a serial line. One caller reads and
/// one writes at a time; the two may overlap. Disposing it ends both.
/// </summary>
public interface ITerminalChannel : IAsyncDisposable
{
    /// <summary>Reads output as it arrives.</summary>
    /// <param name="buffer">Receives the bytes.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>The number of bytes; 0 once the far end has closed.</returns>
    /// <exception cref="IOException">The connection was lost.</exception>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel);

    /// <summary>Sends input. It can wait as long as the far end does not read.</summary>
    /// <param name="data">The bytes.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="IOException">The far end has closed or the connection was lost.</exception>
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel);

    /// <summary>Tells the far end the size of the screen; does nothing once it has closed.</summary>
    /// <param name="size">The size.</param>
    void Resize(TerminalSize size);

    /// <summary>
    /// Tells the far end the size of the screen in cells and in pixels; does nothing once it has closed.
    /// </summary>
    /// <param name="size">The size in cells.</param>
    /// <param name="cell">
    /// The size of a cell; <see cref="CellPixels.Of"/> gives the pixels to send. The default value sends 0
    /// by 0, which stands for unknown.
    /// </param>
    void Resize(TerminalSize size, CellPixels cell);

    /// <summary>Waits for the program at the far end to stop.</summary>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>How it stopped, or null when the far end does not say.</returns>
    /// <exception cref="IOException">The connection was lost first.</exception>
    Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel);
}
