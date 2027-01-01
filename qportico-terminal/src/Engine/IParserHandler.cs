namespace QPortico.Terminal.Engine;

/// <summary>
/// Receives what the parser finds, in the order of the output. Spans, parameters and commands are
/// valid only during the call. A handler must not call the parser.
/// </summary>
internal interface IParserHandler
{
    /// <summary>
    /// True to stop the parser. It reads this after each call and returns from
    /// <see cref="Parser.Write"/> with the rest unread; the owner sets it to false before it
    /// writes the rest. Two cases continue with one more byte, so that every write makes progress:
    /// the end of a canceled picture, and a character held from the last write that turns out invalid.
    /// That byte can be text, a control, SUB, or itself invalid, which gives a second U+FFFD.
    /// </summary>
    bool Paused { get; }

    /// <summary>Printable ASCII, U+0020 to U+007E.</summary>
    /// <param name="text">1 to <see cref="Parser.LongestRun"/> characters.</param>
    void Print(ReadOnlySpan<byte> text);

    /// <summary>
    /// Any character from U+00A0 up, combining marks, format and direction characters, line
    /// separators and noncharacters included: the handler decides which of them reach a cell.
    /// U+FFFD also stands for invalid UTF-8, U+2426 for SUB.
    /// </summary>
    /// <param name="scalar">The code point; never a surrogate.</param>
    void Print(int scalar);

    /// <summary>
    /// A control below U+0020 other than SUB and ESC. CAN comes here only outside sequences and
    /// strings, which it otherwise ends. Most controls have no function.
    /// </summary>
    /// <param name="control">The control.</param>
    void Execute(byte control);

    /// <summary>An escape sequence. <c>ESC \</c> comes here when it ends no string.</summary>
    /// <param name="name">The sequence.</param>
    void Escape(SequenceName name);

    /// <summary>
    /// A control sequence. Only <c>CSI m</c> can have subparameters. <c>CSI m</c> without a
    /// parameter has a <see cref="Parameters.Count"/> of 0 and still means <c>CSI 0 m</c>.
    /// </summary>
    /// <param name="name">The sequence.</param>
    /// <param name="parameters">The parameters.</param>
    void Control(SequenceName name, Parameters parameters);

    /// <summary>An OSC string.</summary>
    /// <param name="command">The string.</param>
    void SystemCommand(SystemCommand command);

    /// <summary>
    /// An OSC string over <see cref="Parser.LongestString"/> bytes. It must not act, but a link
    /// (8) ends the link before it, so that later text does not belong to that one. So does
    /// <see cref="SystemCommand.NoNumber"/>, because the string can be a link.
    /// </summary>
    /// <param name="number">
    /// As <see cref="Engine.SystemCommand.Number"/>; also <see cref="SystemCommand.NoNumber"/> when
    /// the part that was kept holds no semicolon.
    /// </param>
    void LongSystemCommand(int number);

    /// <summary>The string of a setting query, <c>DCS $ q</c>.</summary>
    /// <param name="setting">
    /// At most <see cref="Parser.LongestString"/> bytes as received, without C0 and DEL. They can
    /// be invalid UTF-8.
    /// </param>
    void SettingQuery(ReadOnlySpan<byte> setting);

    /// <summary>The start of a Sixel picture, <c>DCS q</c> with or without parameters.</summary>
    /// <param name="parameters">The parameters, without subparameters.</param>
    void BeginPicture(Parameters parameters);

    /// <summary>
    /// A part of the data of a picture. Where it is cut has no meaning, and its length in all has no
    /// limit.
    /// </summary>
    /// <param name="data">
    /// 1 to <see cref="Parser.LongestPicturePart"/> bytes as received: any but BEL, CAN, SUB and ESC.
    /// </param>
    void Picture(ReadOnlySpan<byte> data);

    /// <summary>
    /// The end of a picture. It comes once for each start, unless the output ends before.
    /// </summary>
    /// <param name="complete">False when it was canceled and must not show.</param>
    void EndPicture(bool complete);
}
