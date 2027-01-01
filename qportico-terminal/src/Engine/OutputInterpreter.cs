using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Interprets the output of a program and holds the state of its terminal. It creates the classes
/// that do the work and connects them. One caller at a time.
/// </summary>
internal sealed class OutputInterpreter
{
    private readonly ITerminalEmulatorEvents _events;
    private readonly WriteReport _report = new();
    private readonly Replies _replies;
    private readonly OutputHandler _handler;
    private readonly Parser _parser;
    private readonly Resizer _resizer;
    private readonly PictureCommand _picture;
    private bool _isBusy;

    /// <summary>Creates a blank terminal.</summary>
    /// <param name="size">The size.</param>
    /// <param name="scrollback">The rows to keep above the main screen.</param>
    /// <param name="colors">The starting colors.</param>
    /// <param name="events">Receives answers and what else the output causes.</param>
    /// <param name="budget">Limits the work of one write.</param>
    /// <param name="answersColors">True to answer queries for colors.</param>
    /// <param name="store">Keeps the pictures; null for one with the standard limits.</param>
    /// <param name="receiver">Takes the pictures instead of the screen.</param>
    /// <exception cref="ArgumentException">There are not 16 numbered colors.</exception>
    internal OutputInterpreter(
        TerminalSize size,
        Scrollback scrollback,
        TerminalColors colors,
        ITerminalEmulatorEvents events,
        WorkBudget budget,
        bool answersColors = false,
        PictureStore? store = null,
        IPictureReceiver? receiver = null
    )
    {
        _events = events;
        Budget = budget;
        store ??= new PictureStore(budget);
        scrollback.Pool.Pictures = store;
        Screen = new Screen(size, scrollback, Links);
        _replies = new Replies(events, answersColors);
        Palette = new Palette(colors);
        var scroller = new Scroller(Screen, budget);
        var eraser = new Eraser(Screen, budget);
        var printer = new Printer(Screen, scroller, budget);
        Modes = new ModeSet(Screen, eraser);
        Pictures = new PicturePlacer(Screen, scroller, Modes, store, budget);
        _picture = new PictureCommand(budget, Modes, receiver ?? Pictures);
        _handler = new OutputHandler(
            printer,
            new ControlDispatch(Screen, printer, eraser, scroller, Modes),
            new StateDispatch(Screen, Modes, Palette, _report.Titles, budget),
            new Queries(
                Screen,
                Modes,
                Palette,
                new GraphicsReport(Screen, Modes, Pictures, _replies),
                _replies
            ),
            new StringCommands(
                _report.Titles,
                new ColorCommands(Palette, Modes, _replies),
                new LinkCommand(Screen, Links, budget),
                _report.Copies
            ),
            _picture,
            _report,
            _replies,
            budget
        );
        _parser = new Parser(_handler);
        _resizer = new Resizer(Screen);
    }

    /// <summary>The screen.</summary>
    internal Screen Screen { get; }

    /// <summary>The modes.</summary>
    internal ModeSet Modes { get; }

    /// <summary>The colors.</summary>
    internal Palette Palette { get; }

    /// <summary>The links of the screen's cells.</summary>
    internal LinkTable Links { get; } = new();

    /// <summary>Places the pictures.</summary>
    internal PicturePlacer Pictures { get; }

    /// <summary>The work of the last write.</summary>
    internal WorkBudget Budget { get; }

    /// <inheritdoc cref="ITerminalEmulator.HiddenBytes"/>
    internal long HiddenBytes => _parser.SwallowedBytes;

    /// <inheritdoc cref="ITerminalEmulator.ReceivingPicture"/>
    internal bool ReceivingPicture => _picture.IsReceiving;

    /// <summary>Interprets output until its end, or until a limit or a file transfer.</summary>
    /// <param name="output">The bytes, as received.</param>
    /// <param name="work">The work done for it already, for <see cref="Budget"/>.</param>
    /// <returns>
    /// The bytes read, at least one of any output. The caller passes the rest again; nothing is lost
    /// or done twice.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The receiver of the events called this, or threw in an earlier write.
    /// </exception>
    internal int Write(ReadOnlySpan<byte> output, int work = 0)
    {
        if (_isBusy)
        {
            throw new InvalidOperationException("Called by, or after a failure of, the receiver");
        }
        _isBusy = true;
        Budget.Restore();
        Budget.Add(work);
        _replies.Restore();
        var read = _parser.Write(output);
        _report.Raise(_events);
        _isBusy = false;
        return read;
    }

    /// <summary>Changes the size, between two calls of <see cref="Write"/>.</summary>
    /// <param name="size">The new size.</param>
    internal void Resize(TerminalSize size)
    {
        _handler.Interrupt();
        _resizer.Resize(size);
    }

    /// <summary>Sets the user's colors, and tells a program that asked whether they are light.</summary>
    /// <param name="colors">The colors.</param>
    /// <exception cref="ArgumentException">There are not 16 numbered colors.</exception>
    internal void SetColors(TerminalColors colors)
    {
        var wasLight = Palette.IsLight;
        Palette.Start(colors);
        if (Modes[Mode.SchemeReports] && Palette.IsLight != wasLight)
        {
            _replies.Scheme(Palette.IsLight);
        }
    }

    /// <inheritdoc cref="ITerminalEmulator.SetPictures"/>
    internal void SetPictures(bool shown)
    {
        Modes.ShowsPictures = shown;
        if (!shown)
        {
            _picture.End(false);
        }
    }

    /// <summary>
    /// Does what RIS does. CAN before it ends a sequence or string that has no end yet.
    /// </summary>
    /// <param name="keepsText">True to keep the scrollback and the text of the main screen.</param>
    internal void Reset(bool keepsText)
    {
        for (var rest = keepsText ? "\u0018"u8 : "\u0018\ec"u8; !rest.IsEmpty; )
        {
            rest = rest[Write(rest)..];
        }
        if (keepsText)
        {
            Screen.ResetState();
            Modes.Reset();
            Palette.Reset();
        }
    }

    /// <inheritdoc cref="ITerminalEmulator.EndUpdate"/>
    internal void EndUpdate() => Modes[Mode.Updating] = false;

    /// <inheritdoc cref="ITerminalEmulator.ShowOutput"/>
    internal void ShowOutput() => _parser.EndString();
}
