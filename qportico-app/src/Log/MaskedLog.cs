using Microsoft.Extensions.Logging;
using QPortico.Core.Ssh;

namespace QPortico.App.Log;

/// <summary>A log whose lines and exceptions go through a mask. A session writes to it alone.</summary>
/// <param name="log">Gets the lines.</param>
/// <param name="mask">Hides the names of users in paths.</param>
internal sealed class MaskedLog(ILogger log, UserNameMask mask) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => log.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => log.IsEnabled(logLevel);

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }
        log.Log(
            logLevel,
            eventId,
            mask.Apply(formatter(state, exception)),
            exception is null ? null : new MaskedException(mask.Apply(exception.ToString())),
            (text, _) => text
        );
    }

    /// <summary>The text of an exception, with those behind it and where they came from.</summary>
#pragma warning disable CA1032, CA1064 // Nobody throws it.
    private sealed class MaskedException(string text) : Exception(text)
#pragma warning restore CA1032, CA1064
    {
        public override string ToString() => Message;
    }
}
