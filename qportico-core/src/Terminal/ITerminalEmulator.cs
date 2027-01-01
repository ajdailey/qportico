namespace QPortico.Core.Terminal;

/// <summary>
/// Interprets a program's output and holds the screen. Confined to one caller at a time; only a
/// <see cref="TerminalFrame"/> may leave it for another thread. The output is untrusted: the
/// emulator does not read the clipboard, move or resize the window, or report the title or the
/// screen's text back to the program. A request to write the clipboard goes to
/// <see cref="ITerminalEmulatorEvents.CopyRequested"/>, whose receiver decides.
/// </summary>
public interface ITerminalEmulator : IDisposable
{
    /// <summary>The size of the screen.</summary>
    TerminalSize Size { get; }

    /// <summary>True while the program is in the middle of a screen update it marked, so a frame would show half of it. The caller limits how long it waits.</summary>
    bool Updating { get; }

    /// <summary>
    /// The bytes the program sent since it began a control string that has no end yet; 0 while
    /// output shows. Such a string hides all output, and the emulator never ends it by itself.
    /// </summary>
    long HiddenBytes { get; }

    /// <summary>
    /// True when the string that <see cref="HiddenBytes"/> counts is a picture. <see cref="ShowOutput"/>
    /// drops it.
    /// </summary>
    bool ReceivingPicture { get; }

    /// <summary>
    /// Interprets output. A character may be split between two calls. It may return before the
    /// end, so that the caller can stop; pass the rest again.
    /// </summary>
    /// <param name="output">The bytes, as received.</param>
    /// <returns>The bytes interpreted: at least 1, unless there are none.</returns>
    int Write(ReadOnlySpan<byte> output);

    /// <summary>Changes the size and wraps the lines again.</summary>
    /// <param name="size">The size.</param>
    void Resize(TerminalSize size);

    /// <summary>
    /// Changes the starting colors; what the program changed itself is reset. A program that asked for
    /// it is told when the background turns from light to dark or back.
    /// </summary>
    /// <param name="colors">The colors.</param>
    void SetColors(TerminalColors colors);

    /// <summary>
    /// Sets the size of a cell for later pictures and for programs that ask for it. Pictures there are keep
    /// their size.
    /// </summary>
    /// <param name="cell">
    /// The size; <see cref="CellPixels.Limited"/> is applied. It is <see cref="CellPixels.Standard"/> before.
    /// </param>
    void SetCellPixels(CellPixels cell);

    /// <summary>
    /// Shows pictures or not. Off, later pictures are ignored and one that is arriving is dropped, and
    /// programs are told neither of pictures nor of the size of a cell. Pictures that show stay. On at the start.
    /// </summary>
    /// <param name="shown">True to show them.</param>
    void SetPictures(bool shown);

    /// <summary>Returns what the terminal shows now.</summary>
    TerminalFrame Capture();

    /// <summary>Ends a marked update the program did not finish in time.</summary>
    void EndUpdate();

    /// <summary>
    /// Ends the control string that hides the output, if there is one. Later output shows; what was
    /// hidden is lost.
    /// </summary>
    void ShowOutput();

    /// <summary>
    /// Sends a key to the program and shows the live screen, except for a release or a modifier key. A program
    /// learns of those only when it asked.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>False when the key sends nothing.</returns>
    bool Press(TerminalKeyPress key);

    /// <summary>Sends typed text that belongs to no single key, and shows the live screen.</summary>
    /// <param name="text">The text, as the keyboard or an input method composed it.</param>
    void Type(string text);

    /// <summary>
    /// Sends pasted text: line ends become carriage returns, other control characters are dropped,
    /// and the text is marked as pasted when the program asked for that.
    /// </summary>
    /// <param name="text">The text.</param>
    void Paste(string text);

    /// <summary>
    /// Sends a mouse event when the program asked for it. On the second screen a wheel step the
    /// program did not ask for sends arrow keys.
    /// </summary>
    /// <param name="mouse">The event.</param>
    /// <returns>False when nothing was sent.</returns>
    bool Send(TerminalMouse mouse);

    /// <summary>Tells the program whether the terminal has the focus, when it asked.</summary>
    /// <param name="focused">True when it has.</param>
    void Focus(bool focused);

    /// <summary>Scrolls the view; new output does not move it until it is back at 0.</summary>
    /// <param name="offset">The rows to show above the live screen; limited to what exists.</param>
    void ScrollTo(int offset);

    /// <summary>Starts a selection, replacing the one there is.</summary>
    /// <param name="column">The column.</param>
    /// <param name="row">The visible row.</param>
    /// <param name="unit">What the selection grows by.</param>
    void StartSelection(int column, int row, SelectionUnit unit);

    /// <summary>Moves the end of the selection.</summary>
    /// <param name="column">The column.</param>
    /// <param name="row">The visible row.</param>
    void ExtendSelection(int column, int row);

    /// <summary>Selects the scrollback and the screen.</summary>
    void SelectAll();

    /// <summary>Removes the selection.</summary>
    void ClearSelection();

    /// <summary>
    /// The selected text as it was when the user selected it, without the blanks at the end of a line;
    /// a wrapped line is one line. Empty without a selection. The program can change what shows
    /// there: see <see cref="TerminalFrame.SelectionChanged"/>. Rows that leave the scrollback leave
    /// the text too.
    /// </summary>
    /// <param name="cancel">Ends the work, which grows with the length of the text.</param>
    /// <exception cref="OperationCanceledException">It was canceled.</exception>
    string SelectedText(CancellationToken cancel = default);

    /// <summary>
    /// Sets the characters of a word for later selections. A selection stays as it is and grows by
    /// the new ones.
    /// </summary>
    /// <param name="words">The characters.</param>
    void SetWordCharacters(WordCharacters words);

    /// <summary>
    /// Sets what to search for. Frames mark the matches in the visible rows, also in output that comes
    /// later, until <see cref="EndSearch"/>. No match is the current one before <see cref="Find"/>.
    /// The work is done by jobs, see <see cref="TakeSearchJob"/>.
    /// </summary>
    /// <param name="search">What to search for. Both forms of an accented letter are equal.</param>
    /// <returns>
    /// <see cref="SearchStart.Ready"/>, or why not; then there is no search, not even an earlier one.
    /// </returns>
    SearchStart StartSearch(TerminalSearch search);

    /// <summary>
    /// Begins to look for a match in the scrollback and on the screen: from the current one or, when
    /// that does not show, from the edge of the view. At the end it goes on once from the other end.
    /// It replaces a search for a match that is still running.
    /// </summary>
    /// <param name="direction">Where to look.</param>
    /// <returns>
    /// <see cref="SearchStatus.Searching"/>, or <see cref="SearchStatus.None"/> when nothing was set.
    /// </returns>
    SearchStatus Find(SearchDirection direction);

    /// <summary>
    /// Copies text for the next piece of work of a search. Run the job on another thread, then give it
    /// to <see cref="ReturnSearchJob"/>; every other member may be called in between. Call this after
    /// <see cref="StartSearch"/>, <see cref="Find"/>, each <see cref="Capture"/> and each returned job.
    /// </summary>
    /// <remarks>
    /// A frame shows new text without marks, because its matches are not known yet. Capture again after
    /// a job came back. Under output that changes the whole screen between two frames, leave the output
    /// for some milliseconds until the job is back, or no frame has marks.
    /// </remarks>
    /// <returns>The job, or null when there is nothing to do or another one has to come back.</returns>
    ISearchJob? TakeSearchJob();

    /// <summary>
    /// Takes the results of a job, if they still fit the text. Each job must come back once, also one
    /// that was not run.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <returns>
    /// How far the search for a match is. One that was found is the current one and the view shows it.
    /// </returns>
    /// <exception cref="ArgumentException">The job is not out.</exception>
    /// <exception cref="InvalidOperationException">The job is still running.</exception>
    SearchStatus ReturnSearchJob(ISearchJob job);

    /// <summary>
    /// Ends the search and its marks. A job that still runs stops soon and forgets its text.
    /// </summary>
    void EndSearch();

    /// <summary>Removes the rows above the main screen and shows the live screen.</summary>
    void ClearScrollback();

    /// <summary>
    /// Puts the terminal into its first state, as the program can with a full reset: no text, no
    /// scrollback, no modes. It also ends an unfinished control string. What the caller set stays,
    /// and so does the title.
    /// </summary>
    /// <param name="keepsText">
    /// True to keep the scrollback and the text of the main screen, with the cursor in its place there; the
    /// second screen is left and cleared. The view shows the live screen.
    /// </param>
    void Reset(bool keepsText = false);
}

/// <summary>
/// Receives what an emulator produces, during a call to it and on the caller's thread.
/// </summary>
public interface ITerminalEmulatorEvents
{
    /// <summary>Bytes for the program: keys, pasted text, mouse events.</summary>
    /// <param name="input">The bytes; not reused.</param>
    void Input(ReadOnlyMemory<byte> input);

    /// <summary>
    /// The terminal's answer to a query in the output, or a report the program turned on. A program
    /// can cause any number of these, so the receiver bounds what it holds. Colors are given only
    /// where <see cref="ITerminalEmulatorFactory.Create"/> allowed it; whether the user's background
    /// is light or dark is told in any case.
    /// </summary>
    /// <param name="reply">The bytes; not reused.</param>
    void Reply(ReadOnlyMemory<byte> reply);

    /// <summary>The program set the title.</summary>
    /// <param name="title">The title: no control characters, at most 256 characters.</param>
    void Title(string title);

    /// <summary>The program rang the bell.</summary>
    void Bell();

    /// <summary>
    /// The program asks to put text on the clipboard. Nothing is copied and the program gets no
    /// answer. Ask the user, or check a permission the user gave.
    /// </summary>
    /// <param name="request">
    /// The text: not empty, at most 6,141 characters, no control characters other than tabs and line
    /// ends. Untrusted: a line in it can be a command.
    /// </param>
    void CopyRequested(TerminalCopyRequest request);

    /// <summary>
    /// The output holds the start of a ZMODEM transfer. <see cref="ITerminalEmulator.Write"/>
    /// returns right after it, so that a receiver can take the rest of the output. Otherwise pass
    /// the rest again, and it shows as text. Any program can print this start, so ask the user before
    /// a transfer.
    /// </summary>
    /// <param name="direction">Which side has the files.</param>
    void TransferOffered(TransferDirection direction);
}

/// <summary>Which side has the files of a transfer.</summary>
public enum TransferDirection
{
    /// <summary>The program waits to send files, as <c>sz</c> does.</summary>
    FromHost,

    /// <summary>The program waits for files, as <c>rz</c> does.</summary>
    ToHost,
}

/// <summary>Creates emulators.</summary>
public interface ITerminalEmulatorFactory
{
    /// <summary>Creates an emulator.</summary>
    /// <param name="size">The size of the screen.</param>
    /// <param name="scrollback">
    /// The most rows kept above the screen. Fewer are kept when they need too much memory; the
    /// oldest go first.
    /// </param>
    /// <param name="colors">The starting colors.</param>
    /// <param name="events">Receives what it produces.</param>
    /// <param name="words">The characters of a word; null for the standard ones.</param>
    /// <param name="answersColors">
    /// True to answer when a program asks for colors (OSC 4, 10, 11, 12). This is a risk, so it needs
    /// the user's choice for a host: a shell takes an answer nobody waits for as typed text. A
    /// hostile file that the user shows can ask and choose the color, and its answer
    /// <c>rgb:1010/1010/1010</c> then names a program beside the file, which Enter runs. Programs can
    /// set colors in either case.
    /// </param>
    ITerminalEmulator Create(
        TerminalSize size,
        int scrollback,
        TerminalColors colors,
        ITerminalEmulatorEvents events,
        WordCharacters? words = null,
        bool answersColors = false
    );
}
