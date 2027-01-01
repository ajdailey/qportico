using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// A terminal of our own. It connects the output, what shows, the selection and the input. It has
/// no task, timer or lock.
/// </summary>
internal sealed class EngineEmulator : ITerminalEmulator
{
    private readonly ITerminalEmulatorEvents _events;
    private readonly OutputInterpreter _output;
    private readonly RowSpace _rows;
    private readonly Viewport _view;
    private readonly SelectionRange _selection;
    private readonly TextSearch _search;
    private readonly SearchMarks _marks;
    private readonly SearchJobs _jobs;
    private readonly FrameComposer _frames;
    private readonly TimeSpan? _longestLook;

    /// <summary>Creates a blank terminal.</summary>
    /// <param name="size">The size of the screen.</param>
    /// <param name="scrollback">The most rows kept above the screen.</param>
    /// <param name="colors">The starting colors.</param>
    /// <param name="events">Receives what it produces.</param>
    /// <param name="words">The characters of a word; null for the standard ones.</param>
    /// <param name="budget">Limits the work of one write; null for the standard limit.</param>
    /// <param name="clock">Limits the time of a search.</param>
    /// <param name="partCells">The cells of a line that are searched together.</param>
    /// <param name="longestLook">The limit of one look of a pattern; null for the standard one.</param>
    /// <param name="answersColors">True to answer queries for colors.</param>
    /// <param name="pictures">The memory for the pictures of all terminals; null for no such limit.</param>
    /// <exception cref="ArgumentOutOfRangeException">The scrollback is negative.</exception>
    /// <exception cref="ArgumentException">The palette does not have 16 colors.</exception>
    internal EngineEmulator(
        TerminalSize size,
        int scrollback,
        TerminalColors colors,
        ITerminalEmulatorEvents events,
        WordCharacters? words = null,
        WorkBudget? budget = null,
        TimeProvider? clock = null,
        int partCells = LineParts.Cells,
        TimeSpan? longestLook = null,
        bool answersColors = false,
        PictureBudget? pictures = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(scrollback);
        _events = events;
        budget ??= new WorkBudget();
        _output = new OutputInterpreter(
            size,
            new Scrollback(scrollback, new PagePool()),
            colors,
            events,
            budget,
            answersColors,
            new PictureStore(budget, pictures)
        );
        _rows = new RowSpace(_output.Screen);
        _view = new Viewport(_output.Screen);
        _selection = new SelectionRange(
            _output.Screen,
            new WordRules(words ?? WordCharacters.Standard)
        );
        clock ??= TimeProvider.System;
        _longestLook = longestLook;
        var parts = new LineParts(_rows, _output.Screen, partCells);
        _search = new TextSearch(_output.Screen, _view, parts, clock);
        _marks = new SearchMarks(_output.Screen, _search, parts, clock);
        _jobs = new SearchJobs(_search, _marks);
        _frames = new FrameComposer(
            _output.Screen,
            _output.Modes,
            _output.Palette,
            _selection,
            _marks
        );
    }

    /// <inheritdoc/>
    public TerminalSize Size => new(_output.Screen.Columns, _output.Screen.Lines);

    /// <inheritdoc/>
    public bool Updating => _output.Modes[Mode.Updating];

    /// <inheritdoc/>
    public long HiddenBytes => _output.HiddenBytes;

    /// <inheritdoc/>
    public bool ReceivingPicture => _output.ReceivingPicture;

    /// <inheritdoc/>
    public int Write(ReadOnlySpan<byte> output)
    {
        var read = _output.Write(output, _selection.BeforeOutput());
        Follow();
        return read;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The view keeps its distance from the live screen. A new width removes the selection, because
    /// the text moves to other rows, and ends a search for a match.
    /// </remarks>
    public void Resize(TerminalSize size)
    {
        if (size == Size)
        {
            return;
        }
        var isMoved = size.Columns != Size.Columns;
        if (isMoved)
        {
            _selection.Clear();
        }
        _selection.BeforeOutput();
        _view.Resize(_output, size);
        Follow(isMoved);
    }

    /// <inheritdoc/>
    public void SetColors(TerminalColors colors) => _output.SetColors(colors);

    /// <inheritdoc/>
    public void SetCellPixels(CellPixels cell) => _output.Pictures.Cell = cell;

    /// <inheritdoc/>
    public void SetPictures(bool shown) => _output.SetPictures(shown);

    /// <inheritdoc/>
    public TerminalFrame Capture() => _frames.Compose(_view.Top);

    /// <inheritdoc/>
    public void EndUpdate() => _output.EndUpdate();

    /// <inheritdoc/>
    public void ShowOutput() => _output.ShowOutput();

    /// <inheritdoc/>
    public bool Press(TerminalKeyPress key)
    {
        var modes = _output.Modes;
        var sent = modes.Keys.Encode(key)
            ?? KeyEncoder.Encode(
                key,
                modes[Mode.ApplicationCursor],
                modes[Mode.ApplicationKeypad],
                modes[Mode.NewLine]
            );
        // A user who scrolls back can still hold a key, and holds one to select a rectangle.
        return key.Action == TerminalKeyAction.Release || key.Key >= TerminalKey.CapsLock
            ? Input(sent)
            : SendKeys(sent);
    }

    /// <inheritdoc/>
    public void Type(string text) =>
        SendKeys(KittyKeyEncoder.Text(text, _output.Modes.Keys.Current));

    /// <inheritdoc/>
    /// <remarks>Shows the live screen, as typing does.</remarks>
    public void Paste(string text) =>
        SendKeys(KeyEncoder.Paste(text, _output.Modes[Mode.BracketedPaste]));

    /// <inheritdoc/>
    public bool Send(TerminalMouse mouse)
    {
        var (column, row) = (Column(mouse.Column), RowNumber(mouse.Row) - _rows.Live);
        // The program does not know the rows of the scrollback.
        if (row < 0)
        {
            return false;
        }
        var modes = _output.Modes;
        if (
            mouse.Action is MouseAction.WheelUp or MouseAction.WheelDown
            && modes.Mouse is MouseTracking.None or MouseTracking.Press
        )
        {
            return _output.Screen.IsAlternate
                && modes[Mode.AlternateScroll]
                && Input(KeyEncoder.WheelArrows(mouse.Action, modes[Mode.ApplicationCursor]));
        }
        return Input(
            MouseEncoder.Encode(mouse, column, (int)row, modes.Mouse, modes[Mode.SgrMouse])
        );
    }

    /// <inheritdoc/>
    public void Focus(bool focused)
    {
        if (_output.Modes[Mode.Focus])
        {
            Input(focused ? "\e[I" : "\e[O");
        }
    }

    /// <inheritdoc/>
    public void ScrollTo(int offset) => _view.ScrollTo(offset);

    /// <inheritdoc/>
    public void StartSelection(int column, int row, SelectionUnit unit) =>
        _selection.Start(new TextPosition(RowNumber(row), Column(column)), unit);

    /// <inheritdoc/>
    public void ExtendSelection(int column, int row) =>
        _selection.Extend(new TextPosition(RowNumber(row), Column(column)));

    /// <inheritdoc/>
    public void SelectAll() => _selection.All();

    /// <inheritdoc/>
    public void ClearSelection() => _selection.Clear();

    /// <inheritdoc/>
    public string SelectedText(CancellationToken cancel = default) => _selection.Text(cancel);

    /// <inheritdoc/>
    public void SetWordCharacters(WordCharacters words) => _selection.Words = new WordRules(words);

    /// <inheritdoc/>
    public SearchStart StartSearch(TerminalSearch search)
    {
        var start = SearchQuery.Create(search, out var query, _longestLook);
        SetQuery(query);
        return start;
    }

    /// <inheritdoc/>
    public SearchStatus Find(SearchDirection direction)
    {
        _jobs.DropFind();
        _marks.Restore();
        _search.Find(direction);
        return _search.Status;
    }

    /// <inheritdoc/>
    public ISearchJob? TakeSearchJob() => _jobs.Take();

    /// <inheritdoc/>
    public SearchStatus ReturnSearchJob(ISearchJob job)
    {
        _jobs.Return(job);
        return _search.Status;
    }

    /// <inheritdoc/>
    public void EndSearch() => SetQuery(null);

    /// <inheritdoc/>
    public void ClearScrollback()
    {
        _output.Screen.Scrollback.Clear();
        Follow();
    }

    /// <inheritdoc/>
    public void Reset(bool keepsText = false)
    {
        _output.Reset(keepsText);
        _view.ScrollTo(0);
        Follow();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Other terminals can use the memory of the pictures. All other memory goes with the object. A
    /// running job forgets its text.
    /// </remarks>
    public void Dispose()
    {
        EndSearch();
        _output.Screen.Pictures?.Close();
    }

    private void SetQuery(SearchQuery? query)
    {
        _jobs.Drop();
        _search.Start(query);
        _marks.Clear();
    }

    private void Follow(bool isMoved = false)
    {
        _selection.Follow();
        _search.Follow(isMoved);
        if (_search.Status == SearchStatus.Interrupted)
        {
            _jobs.DropFind();
        }
    }

    private long RowNumber(int row) => _view.Top + Math.Clamp(row, 0, _output.Screen.Lines - 1);

    private int Column(int column) => Math.Clamp(column, 0, _output.Screen.Columns - 1);

    private bool SendKeys(string text)
    {
        if (!Input(text))
        {
            return false;
        }
        _view.ScrollTo(0);
        return true;
    }

    private bool Input(string text) => Input(Encoding.UTF8.GetBytes(text));

    private bool Input(byte[] input)
    {
        if (input.Length == 0)
        {
            return false;
        }
        _events.Input(input);
        return true;
    }
}
