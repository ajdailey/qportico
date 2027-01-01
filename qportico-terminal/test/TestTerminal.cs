using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests;

/// <summary>
/// An emulator that records what it reports. Time stands still for it, so that a busy computer does
/// not cut a search short.
/// </summary>
internal sealed class TestTerminal : ITerminalEmulatorEvents, IDisposable
{
    internal static readonly TerminalColors Colors = new(
        new Rgb(0xD0D0D0),
        new Rgb(0x101010),
        new Rgb(0xFFAA00),
        [.. Enumerable.Range(0, 16).Select(i => new Rgb(0x111111 * i))]
    );

    private readonly StringBuilder _input = new();
    private readonly StringBuilder _replies = new();

    internal TestTerminal(
        int columns = 20,
        int rows = 5,
        int scrollback = 100,
        int work = WorkBudget.Limit,
        TimeProvider? clock = null,
        int partCells = LineParts.Cells,
        TimeSpan? longestLook = null,
        bool answersColors = false
    )
    {
        Emulator = new EngineEmulator(
            new TerminalSize(columns, rows),
            scrollback,
            Colors,
            this,
            budget: new WorkBudget(work),
            clock: clock ?? new ManualClock(),
            partCells: partCells,
            // .NET measures it in real time, which a busy computer can take from any look.
            longestLook: longestLook ?? TestSettings.Bound,
            answersColors: answersColors
        );
    }

    internal ITerminalEmulator Emulator { get; }

    internal List<string> Titles { get; } = [];

    internal List<TerminalCopyRequest> Copies { get; } = [];

    internal List<TransferDirection> Transfers { get; } = [];

    internal int Bells { get; private set; }

    internal int ReplyCount { get; private set; }

    internal TerminalFrame Frame => Emulator.Capture();

    public void Input(ReadOnlyMemory<byte> input) =>
        _input.Append(Encoding.UTF8.GetString(input.Span));

    public void Reply(ReadOnlyMemory<byte> reply)
    {
        ReplyCount++;
        _replies.Append(Encoding.UTF8.GetString(reply.Span));
    }

    public void Title(string title) => Titles.Add(title);

    public void Bell() => Bells++;

    public void CopyRequested(TerminalCopyRequest request) => Copies.Add(request);

    public void TransferOffered(TransferDirection direction) => Transfers.Add(direction);

    public void Dispose() => Emulator.Dispose();

    internal TestTerminal Write(string output) => Write(Encoding.UTF8.GetBytes(output));

    /// <summary>Writes all, however often the emulator returns early.</summary>
    internal TestTerminal Write(ReadOnlySpan<byte> output)
    {
        while (!output.IsEmpty)
        {
            output = output[Emulator.Write(output)..];
        }
        return this;
    }

    /// <summary>Returns the bytes sent as input since the last call.</summary>
    internal string TakeInput() => Take(_input);

    /// <summary>Returns the answers since the last call.</summary>
    internal string TakeReplies() => Take(_replies);

    internal TerminalCell Cell(int column, int row) => Frame.Row(row)[column];

    /// <summary>The visible rows without the blanks at their ends, joined by <c>|</c>.</summary>
    internal string Screen() => Text(Frame);

    internal string SelectedText() => Emulator.SelectedText(TestContext.Current.CancellationToken);

    /// <summary>The selected cells of the visible rows, the others as dots.</summary>
    internal string Marked()
    {
        var frame = Frame;
        return string.Join(
            '|',
            Enumerable
                .Range(0, frame.Size.Rows)
                .Select(row =>
                    string.Concat(
                        frame
                            .Row(row)
                            .ToArray()
                            .Select(cell => cell.Selected ? cell.Text ?? "_" : ".")
                    )
                )
        );
    }

    /// <summary>
    /// The visible rows as dots, with the text of the matches and that of the current one in capital
    /// letters. A blank or second cell in a match is <c>_</c>.
    /// </summary>
    internal string Matches() => Matches(MarkedFrame);

    internal static string Matches(TerminalFrame frame)
    {
        return string.Join(
            '|',
            Enumerable
                .Range(0, frame.Size.Rows)
                .Select(row => string.Concat(frame.Row(row).ToArray().Select(Show)))
        );

        static string Show(TerminalCell cell) =>
            cell.Style.HasFlag(TerminalStyle.CurrentMatch) ? cell.Text?.ToUpperInvariant() ?? "_"
            : cell.Style.HasFlag(TerminalStyle.Match) ? cell.Text ?? "_"
            : ".";
    }

    /// <summary>
    /// The frame with all its marks. It finishes a search for a match too, when one is running.
    /// </summary>
    internal TerminalFrame MarkedFrame
    {
        get
        {
            var frame = Frame;
            while (Emulator.TakeSearchJob() is { } job)
            {
                job.Run(CancellationToken.None);
                Emulator.ReturnSearchJob(job);
                frame = Frame;
            }
            return frame;
        }
    }

    /// <summary>Looks for a match until there is a result.</summary>
    internal SearchStatus Find(SearchDirection direction = SearchDirection.Next)
    {
        var status = Emulator.Find(direction);
        while (status == SearchStatus.Searching)
        {
            status = DoJob();
        }
        return status;
    }

    /// <summary>Does one job here and gives it back.</summary>
    internal SearchStatus DoJob()
    {
        var job = Emulator.TakeSearchJob();
        Assert.NotNull(job);
        job.Run(CancellationToken.None);
        return Emulator.ReturnSearchJob(job);
    }

    internal static string Text(TerminalFrame frame) =>
        string.Join('|', Enumerable.Range(0, frame.Size.Rows).Select(row => Text(frame.Row(row))));

    private static string Text(ReadOnlySpan<TerminalCell> row)
    {
        var text = new StringBuilder();
        foreach (var cell in row)
        {
            text.Append(cell.Width == 0 ? "" : cell.Text ?? new string(' ', cell.Width));
        }
        return text.ToString().TrimEnd(' ');
    }

    private static string Take(StringBuilder text)
    {
        var taken = text.ToString();
        text.Clear();
        return taken;
    }
}
