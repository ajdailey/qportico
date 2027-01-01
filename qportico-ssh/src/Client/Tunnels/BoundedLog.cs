using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// Writes a limited number of lines in each span of time, for something that others can cause without end. The rest
/// is dropped. Callable from any thread.
/// </summary>
/// <param name="log">Takes the lines.</param>
/// <param name="time">Measures the span.</param>
/// <param name="most">The lines in one span. The last of several says that no more come.</param>
/// <param name="span">It begins with its first line. With one line in a span, it is the least pause between two.</param>
internal sealed class BoundedLog(IClientLog log, TimeProvider time, int most, TimeSpan span)
    : IClientLog
{
    /// <summary>The usual number of lines.</summary>
    internal const int MostLines = 100;

    /// <summary>The usual span.</summary>
    internal static readonly TimeSpan Span = TimeSpan.FromHours(1);

    private readonly Lock _lock = new();
    private long _start;
    private int _count;

    /// <summary>Takes <see cref="MostLines"/> in a <see cref="Span"/>.</summary>
    internal BoundedLog(IClientLog log, TimeProvider time)
        : this(log, time, MostLines, Span) { }

    public void Information(string text) => Write(log.Information, text);

    public void Warning(string text) => TryWarning(text);

    public void Debug(string text) => Write(log.Debug, text);

    /// <summary>Writes a warning.</summary>
    /// <returns>False when it was dropped.</returns>
    internal bool TryWarning(string text) => Write(log.Warning, text);

    /// <summary>Counts and writes under one lock: nothing comes after the line that says so.</summary>
    private bool Write(Action<string> write, string text)
    {
        lock (_lock)
        {
            if (_count == 0 || time.GetElapsedTime(_start) >= span)
            {
                _start = time.GetTimestamp();
                _count = 0;
            }
            if (_count == most)
            {
                return false;
            }
            _count++;
            write(
                _count == most && most > 1
                    ? $"{text}. Further ones are not logged for up to {span.TotalMinutes} min"
                    : text
            );
            return true;
        }
    }
}
