using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// All answers to a program. Each is built from numbers and the terminal's state, so no text from
/// the program comes back as input. A new answer belongs here, with its longest length.
/// </summary>
/// <remarks>
/// A file that a user shows can ask too, and then the shell takes the answer as typed text. So no
/// answer holds a <c>/</c>, which would name a program beside the file, unless the user allowed
/// colors.
/// </remarks>
/// <param name="events">Receives the answers.</param>
/// <param name="answersColors">True to answer <see cref="Color"/>.</param>
internal sealed class Replies(ITerminalEmulatorEvents events, bool answersColors)
{
    /// <summary>
    /// The bytes of answers after which a write ends, so that its caller can look at how many wait.
    /// </summary>
    internal const int Limit = 4096;

    /// <summary>
    /// The version in the answer to <c>CSI &gt; c</c>. vim uses mouse reports without a limit of 223
    /// columns from 277 on.
    /// </summary>
    private const int ClaimedVersion = 383;

    /// <summary>The bytes of answers since <see cref="Restore"/>.</summary>
    internal int Sent { get; private set; }

    /// <summary>True when the write should end.</summary>
    internal bool IsSpent => Sent >= Limit;

    /// <summary>Makes the whole limit available again.</summary>
    internal void Restore() => Sent = 0;

    /// <summary>
    /// DA1, at most 14 bytes: a VT420 with horizontal scrolling and colors. Nothing else a VT420 has is
    /// claimed.
    /// </summary>
    /// <param name="pictures">True to claim Sixel pictures.</param>
    internal void Attributes(bool pictures) => Send(pictures ? "\e[?64;4;21;22c" : "\e[?64;21;22c");

    /// <summary>DA2, 12 bytes.</summary>
    internal void SecondaryAttributes() => Send($"\e[>41;{ClaimedVersion};0c");

    /// <summary>The operating status, 4 bytes.</summary>
    internal void Status() => Send("\e[0n");

    /// <summary>The cursor's position, at most 15 bytes on a screen of 1,000 by 1,000.</summary>
    /// <param name="line">The row from 1.</param>
    /// <param name="column">The column from 1.</param>
    /// <param name="extended">True for the form with a <c>?</c> and a page.</param>
    internal void Position(int line, int column, bool extended) =>
        Send(extended ? $"\e[?{line};{column};1R" : $"\e[{line};{column}R");

    /// <summary>
    /// Whether the user's background is dark or light, 9 bytes. It must not follow a color of the
    /// program, or a file that is shown could choose the answer.
    /// </summary>
    /// <param name="light">True for light.</param>
    internal void Scheme(bool light) => Send(light ? "\e[?997;2n" : "\e[?997;1n");

    /// <summary>The state of a mode, at most 12 bytes.</summary>
    /// <param name="number">The mode, at most 65,535.</param>
    /// <param name="value">What <see cref="ModeSet"/> reports.</param>
    /// <param name="marked">True for a mode with a <c>?</c>.</param>
    internal void Mode(int number, int value, bool marked) =>
        Send($"\e[{(marked ? "?" : "")}{number};{value}$y");

    /// <summary>The flags of the kitty keyboard protocol, at most 6 bytes.</summary>
    /// <param name="flags">Those of <see cref="ExtendedKeys"/>, 0 to 31.</param>
    internal void Keys(int flags) => Send($"\e[?{flags}u");

    /// <summary>The size in cells, at most 14 bytes.</summary>
    /// <param name="lines">The rows.</param>
    /// <param name="columns">The columns.</param>
    internal void Size(int lines, int columns) => Send($"\e[8;{lines};{columns}t");

    /// <summary>The size of the screen in pixels, at most 16 bytes.</summary>
    /// <param name="height">The rows, at most 65,535.</param>
    /// <param name="width">The columns, likewise.</param>
    internal void ScreenPixels(int height, int width) => Send($"\e[4;{height};{width}t");

    /// <summary>The size of a cell in pixels, at most 12 bytes.</summary>
    /// <param name="height">The rows, at most 256.</param>
    /// <param name="width">The columns, likewise.</param>
    internal void CellPixels(int height, int width) => Send($"\e[6;{height};{width}t");

    /// <summary>The color registers of a picture, 11 bytes.</summary>
    /// <param name="count">The number, at most 1,024.</param>
    internal void GraphicsColors(int count) => Send($"\e[?1;0;{count}S");

    /// <summary>The size a picture can have, at most 17 bytes.</summary>
    /// <param name="width">The columns in pixels, at most 4,096.</param>
    /// <param name="height">The rows, likewise.</param>
    internal void GraphicsSize(int width, int height) => Send($"\e[?2;0;{width};{height}S");

    /// <summary>Why a query for pictures failed, at most 11 bytes.</summary>
    /// <param name="item">What was asked for, at most 65,535.</param>
    /// <param name="reason">1 to 3.</param>
    internal void GraphicsFailure(int item, int reason) => Send($"\e[?{item};{reason}S");

    /// <summary>
    /// The value of a setting, at most 87 bytes: 80 for <c>m</c> with all attributes and three direct
    /// colors, and 7 around it.
    /// </summary>
    /// <param name="value">The value and the name of the setting, or null for one not known.</param>
    internal void Setting(string? value) =>
        Send(value == null ? "\eP0$r\e\\" : $"\eP1$r{value}\e\\");

    /// <summary>
    /// A color, at most 28 bytes, if they are answered. A program can choose all digits around the
    /// two <c>/</c>.
    /// </summary>
    /// <param name="command">The number of the OSC: 4, 10, 11 or 12.</param>
    /// <param name="index">The number of the color for 4, else null.</param>
    /// <param name="color">The color.</param>
    /// <param name="bell">True to end as the query did, with BEL.</param>
    internal void Color(int command, int? index, Rgb color, bool bell)
    {
        if (!answersColors)
        {
            return;
        }
        var name = index is { } number ? $"{command};{number}" : $"{command}";
        var value = $"{color.R:x2}{color.R:x2}/{color.G:x2}{color.G:x2}/{color.B:x2}{color.B:x2}";
        Send($"\e]{name};rgb:{value}{(bell ? "\a" : "\e\\")}");
    }

    private void Send(FormattableString reply) =>
        Send(reply.ToString(CultureInfo.InvariantCulture));

    private void Send(string reply)
    {
        var bytes = Encoding.ASCII.GetBytes(reply);
        Sent += bytes.Length;
        events.Reply(bytes);
    }
}
