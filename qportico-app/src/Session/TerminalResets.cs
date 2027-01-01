using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>
/// Sequences written to the emulator when a program ended without tidying up. Each starts with CAN,
/// which ends a sequence that was cut off.
/// </summary>
internal static class TerminalResets
{
    /// <summary>
    /// Stops mouse, focus and paste reports, so that a drag selects, and hides the cursor. The text
    /// and the second screen stay.
    /// </summary>
    internal static ReadOnlySpan<byte> AtEnd =>
        "\u0018\u001b[?1000l\u001b[?1002l\u001b[?1003l\u001b[?1004l\u001b[?2004l\u001b[?25l"u8;

    /// <summary>
    /// Leaves the second screen, resets the modes (also those of pictures) and the text style, shows the
    /// cursor and starts a new line. The scrollback stays. Leaving the second screen restores the saved
    /// cursor also on the first one, so the cursor is saved before; each screen has its own.
    /// </summary>
    internal static ReadOnlySpan<byte> BeforeConnecting =>
        "\u0018\u001b7\u001b[?1049l\u001b[!p\u001b[?80l\u001b[?8452l\u001b[0m\u001b[?25h\r\n"u8;

    /// <summary>Writes a sequence to its end.</summary>
    /// <param name="emulator">The emulator.</param>
    /// <param name="sequence">The sequence.</param>
    internal static void Write(ITerminalEmulator emulator, ReadOnlySpan<byte> sequence)
    {
        while (!sequence.IsEmpty)
        {
            sequence = sequence[emulator.Write(sequence)..];
        }
    }
}
