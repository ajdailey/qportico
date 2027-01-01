using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>Creates emulators that record their calls.</summary>
internal sealed class FakeTerminals : ITerminalEmulatorFactory
{
    private readonly BlockingCollection<FakeEmulator> _created = [];

    /// <summary>Called by each emulator before it interprets output.</summary>
    internal Action<FakeEmulator>? Writing { get; set; }

    /// <summary>The most bytes an emulator reads in one call.</summary>
    internal int MostRead { get; set; } = int.MaxValue;

    public ITerminalEmulator Create(
        TerminalSize size,
        int scrollback,
        TerminalColors colors,
        ITerminalEmulatorEvents events,
        WordCharacters? words = null,
        bool answersColors = false
    )
    {
        var emulator = new FakeEmulator(this, size, colors, events);
        _created.Add(emulator);
        return emulator;
    }

    internal FakeEmulator Next()
    {
        Assert.True(_created.TryTake(out var emulator, TestSettings.Bound), "No emulator");
        return emulator;
    }
}

/// <summary>
/// Shows the output as text in the first cell and sends what is typed as it is. It fails on a second
/// caller at the same time.
/// </summary>
internal sealed class FakeEmulator(
    FakeTerminals owner,
    TerminalSize size,
    TerminalColors colors,
    ITerminalEmulatorEvents events
) : ITerminalEmulator
{
    private readonly StringBuilder _screen = new();
    private int _callers;
    private long _written;
    private bool _hides;

    /// <summary>The calls, in order; <c>write</c> without its bytes.</summary>
    internal ConcurrentQueue<string> Calls { get; } = [];

    internal TaskCompletionSource Disposed { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal long BytesWritten => Interlocked.Read(ref _written);

    internal int Captures { get; private set; }

    internal TerminalModes Modes { get; set; }

    internal bool TakesWheel { get; set; }

    internal TerminalColors Colors { get; private set; } = colors;

    internal string Selected { get; set; } = "";

    /// <summary>True for a copy that lasts until it is canceled.</summary>
    internal bool HoldsCopy { get; set; }

    internal int Offset { get; private set; }

    public TerminalSize Size { get; private set; } = size;

    public int Write(ReadOnlySpan<byte> output)
    {
        owner.Writing?.Invoke(this);
        output = output[..Math.Min(output.Length, owner.MostRead)];
        var text = Encoding.UTF8.GetString(output);
        Record("write");
        // A small language for the tests: "title:x;", "bell;", "query;", "copy;",
        // "transfer;", "break;", "begin;" and "end;" around a screen update, and "picture;" or
        // "string;" and "shown;" around output that does not show.
        var at = 0;
        HiddenBytes += _hides ? output.Length : 0;
        foreach (var command in text.Split(';').SkipLast(1))
        {
            at += command.Length + 1;
            if (command.StartsWith("title:", StringComparison.Ordinal))
            {
                events.Title(command["title:".Length..]);
            }
            else if (command == "bell")
            {
                events.Bell();
            }
            else if (command == "query")
            {
                events.Reply("reply"u8.ToArray());
            }
            else if (command == "copy")
            {
                events.CopyRequested(new TerminalCopyRequest("copied"));
            }
            else if (command == "transfer")
            {
                events.TransferOffered(TransferDirection.FromHost);
            }
            else if (command is "begin" or "end")
            {
                Updating = command == "begin";
            }
            else if (command is "picture" or "string" or "shown")
            {
                _hides = command != "shown";
                ReceivingPicture = command == "picture";
                HiddenBytes = _hides ? output.Length - at : 0;
            }
            else if (command == "break")
            {
                // As an error that quotes output: it must not reach the log.
                throw new InvalidOperationException("BLOCKTERM");
            }
        }
        _screen.Append(text);
        // Last: a test that waits for it looks at the effects next.
        Interlocked.Add(ref _written, output.Length);
        return output.Length;
    }

    public void Resize(TerminalSize size)
    {
        Record($"resize {size.Columns}x{size.Rows}");
        Size = size;
    }

    public void SetColors(TerminalColors colors)
    {
        Record("colors");
        Colors = colors;
    }

    public TerminalFrame Capture()
    {
        Captures++;
        var cells = new TerminalCell[Size.Columns * Size.Rows];
        cells[0] = new TerminalCell(_screen.ToString(), 1, default, default, default, false);
        return new TerminalFrame(Size, cells, default, default, default, 100, Offset, false, Modes)
        {
            Pictures = Pictures,
        };
    }

    /// <summary>The size of a cell set last.</summary>
    internal CellPixels Cell { get; private set; }

    internal bool ShowsPictures { get; private set; }

    public void SetCellPixels(CellPixels cell) => Cell = cell;

    public void SetPictures(bool shown) => ShowsPictures = shown;

    /// <summary>What later frames show.</summary>
    internal ImmutableArray<PicturePlace> Pictures { get; set; } = [];

    public bool ReceivingPicture { get; private set; }

    public bool Updating { get; private set; }

    public long HiddenBytes { get; private set; }

    public void ShowOutput()
    {
        Record("show output");
        _hides = ReceivingPicture = false;
        HiddenBytes = 0;
    }

    public void EndUpdate()
    {
        Record("end update");
        Updating = false;
    }

    public bool Press(TerminalKeyPress key)
    {
        // As for a program that asked for nothing.
        if (key.Action == TerminalKeyAction.Release || key.Key >= TerminalKey.CapsLock)
        {
            Record($"{key.Action} {key.Key}");
            return false;
        }
        if (key.Text is { } text)
        {
            Type(text);
            return true;
        }
        Record($"press {key.Key}");
        events.Input(Encoding.UTF8.GetBytes($"<{key.Key}>"));
        return true;
    }

    public void Type(string text)
    {
        Record($"type {text}");
        events.Input(Encoding.UTF8.GetBytes(text));
    }

    public void Paste(string text)
    {
        Record($"paste {text}");
        events.Input(Encoding.UTF8.GetBytes(text));
    }

    public bool Send(TerminalMouse mouse)
    {
        Record($"mouse {mouse.Action}");
        return TakesWheel;
    }

    public void Focus(bool focused) => Record($"focus {focused}");

    public void ScrollTo(int offset)
    {
        Record($"scroll {offset}");
        Offset = offset;
    }

    public void StartSelection(int column, int row, SelectionUnit unit) =>
        Record($"select {column},{row} {unit}");

    public void ExtendSelection(int column, int row) => Record($"extend {column},{row}");

    public void SelectAll() => Record("select all");

    public void ClearSelection() => Record("clear");

    public string SelectedText(CancellationToken cancel = default)
    {
        if (HoldsCopy)
        {
            Record("copying");
            cancel.WaitHandle.WaitOne(TestSettings.Bound);
            cancel.ThrowIfCancellationRequested();
        }
        return Selected;
    }

    public void SetWordCharacters(WordCharacters words) => Record("words");

    public SearchStart StartSearch(TerminalSearch search)
    {
        Record("search");
        return SearchStart.Empty;
    }

    public SearchStatus Find(SearchDirection direction)
    {
        Record($"find {direction}");
        return SearchStatus.None;
    }

    public ISearchJob? TakeSearchJob() => null;

    public SearchStatus ReturnSearchJob(ISearchJob job) => SearchStatus.None;

    public void EndSearch() => Record("end search");

    public void ClearScrollback() => Record("clear scrollback");

    public void Reset(bool keepsText = false) => Record($"reset, keeps text {keepsText}");

    public void Dispose()
    {
        Record("dispose");
        Disposed.TrySetResult();
    }

    private void Record(string call)
    {
        Assert.Equal(1, Interlocked.Increment(ref _callers));
        Calls.Enqueue(call);
        Interlocked.Decrement(ref _callers);
    }
}
