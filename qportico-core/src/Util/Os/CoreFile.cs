using System.Runtime.InteropServices;

namespace QPortico.Core.Util.Os;

/// <summary>Linux and macOS: the copy of the memory the system writes when a program crashes.</summary>
internal static class CoreFile
{
    /// <summary>RLIMIT_CORE.</summary>
    private const int _core = 4;

    private static readonly Lock _lock = new();

    /// <summary>The limit before the first change; null without one.</summary>
    private static ulong? _usual;

    /// <summary>
    /// Limits its size for this process. The most it can be raised to stays, so that a program started from here
    /// can raise its own.
    /// </summary>
    /// <param name="bytes">The size.</param>
    /// <returns>Why the system refused, or null.</returns>
    internal static string? Limit(ulong bytes)
    {
        lock (_lock)
        {
            if (UnixCalls.GetLimit(_core, out var limit) != 0)
            {
                return $"error {Marshal.GetLastPInvokeError()}";
            }
            var before = limit.Current;
            limit.Current = Math.Min(bytes, limit.Most);
            if (UnixCalls.SetLimit(_core, in limit) != 0)
            {
                return $"error {Marshal.GetLastPInvokeError()}";
            }
            _usual ??= before;
            return null;
        }
    }

    /// <summary>
    /// Starts a program with the limit from before <see cref="Limit"/>, which it would inherit otherwise. The limit
    /// belongs to the whole process, so a crash of this one during the start can write its memory.
    /// </summary>
    /// <param name="start">Returns when the program has its limits.</param>
    /// <returns>The result of the start.</returns>
    internal static int WithUsualLimit(Func<int> start)
    {
        lock (_lock)
        {
            if (
                _usual is not { } usual
                || UnixCalls.GetLimit(_core, out var limit) != 0
                || limit.Current == usual
            )
            {
                return start();
            }
            var raised = limit with { Current = Math.Min(usual, limit.Most) };
            // Neither call has a reason to fail: both limits were there before.
            _ = UnixCalls.SetLimit(_core, in raised);
            try
            {
                return start();
            }
            finally
            {
                _ = UnixCalls.SetLimit(_core, in limit);
            }
        }
    }
}
