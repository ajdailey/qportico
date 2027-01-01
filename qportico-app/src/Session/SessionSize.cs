using QPortico.Core.Concurrency;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>
/// The size of a session's terminal. While connected, a new one applies only once no other followed for
/// <see cref="SettleTime"/>, so the host gets one change for a burst. Members belong to the session's worker
/// unless they say otherwise.
/// </summary>
/// <param name="workers">Runs the wait.</param>
/// <param name="settle">Waits out <see cref="SettleTime"/>.</param>
/// <param name="send">Passes work to the session's worker; callable from any thread.</param>
/// <param name="tellHost">Tells the host the size, when there is one.</param>
internal sealed class SessionSize(
    Workers workers,
    Func<CancellationToken, Task> settle,
    Action<Action<ITerminalEmulator>> send,
    Action<ScreenSize> tellHost
)
{
    /// <summary>The size until the view reports its own.</summary>
    internal static readonly ScreenSize First = new(new(80, 24), CellPixels.Standard);

    /// <summary>The time without a new size after which the host gets the last one.</summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(100);

    private readonly WantedSize _wanted = new(First);
    private volatile bool _showsPictures;
    private ScreenSize _size;
    private bool _settling;

    /// <summary>
    /// Whether the terminal shows pictures. Without them the host does not learn the size of a cell.
    /// </summary>
    internal bool ShowsPictures
    {
        get => _showsPictures;
        set => _showsPictures = value;
    }

    /// <summary>The size the view last asked for, as the host gets it. Any thread can read it.</summary>
    internal ScreenSize Wanted => ForHost(_wanted.Size);

    /// <summary>The size of the terminal, as the host gets it.</summary>
    internal ScreenSize Current => ForHost(_size);

    /// <summary>Notes what the view asks for. Any thread can call it.</summary>
    /// <returns>False when it is the same.</returns>
    internal bool Ask(ScreenSize size) => _wanted.Set(size);

    /// <summary>Starts with the size the view last asked for, and returns it.</summary>
    internal ScreenSize Begin() => _size = _wanted.Size;

    /// <summary>Applies what the view asked for, at once or after the wait.</summary>
    /// <param name="emulator">The emulator.</param>
    /// <param name="isConnected">Whether a program at the far end draws for the size.</param>
    internal void Change(ITerminalEmulator emulator, bool isConnected)
    {
        if (!isConnected)
        {
            Apply(emulator);
        }
        else if (!_settling)
        {
            _settling = workers.TryStart("session-size", SettleAsync);
        }
    }

    private async Task SettleAsync(CancellationToken stop)
    {
        long seen;
        do
        {
            seen = _wanted.Changes;
            await settle(stop);
        } while (seen != _wanted.Changes);
        send(emulator =>
        {
            _settling = false;
            Apply(emulator);
        });
    }

    private void Apply(ITerminalEmulator emulator)
    {
        var size = _wanted.Size;
        if (size == _size)
        {
            return;
        }
        if (size.Cells != _size.Cells)
        {
            emulator.Resize(size.Cells);
        }
        emulator.SetCellPixels(size.Cell);
        var before = Current;
        _size = size;
        if (Current != before)
        {
            tellHost(Current);
        }
    }

    private ScreenSize ForHost(ScreenSize size) =>
        _showsPictures ? size : size with { Cell = default };
}
