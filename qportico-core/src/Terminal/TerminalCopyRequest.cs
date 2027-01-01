using QPortico.Core.Util;

namespace QPortico.Core.Terminal;

/// <summary>
/// Text that a program wants on the clipboard. A question to the user shows
/// <see cref="TextToShow"/>: the text itself can hold characters that show nothing or change the
/// order of the others, and then look like another command. Do not log either text.
/// </summary>
/// <param name="text">The text, without controls other than tabs and line ends.</param>
public sealed class TerminalCopyRequest(string text)
{
    /// <summary>What to copy, as the program sent it. Never show it.</summary>
    public string TextToCopy { get; } = text;

    /// <summary>
    /// What to show: line ends stay, and U+FFFD stands for each character that is not safe to show, a
    /// single carriage return among them.
    /// </summary>
    public string TextToShow { get; } =
        HostText.Clean(text, new HostTextOptions(text.Length, Lines: true, Replacement: '\uFFFD'));
}
