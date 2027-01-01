using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Adds the log to the output of the running test, which shows when it fails.</summary>
internal sealed class TestLog : ILogger, IClientLog
{
    /// <summary>What it received from INFO up.</summary>
    internal ConcurrentQueue<string> Lines { get; } = [];

    /// <summary>The warnings it received.</summary>
    internal ConcurrentQueue<string> Warnings { get; } = [];

    /// <summary>Called with each line, from the thread that logs it.</summary>
    internal Action<string>? Logged { get; set; }

    public void Information(string text) =>
        Log(LogLevel.Information, default, text, null, (line, _) => line);

    public void Warning(string text) =>
        Log(LogLevel.Warning, default, text, null, (line, _) => line);

    public void Debug(string text) => Log(LogLevel.Debug, default, text, null, (line, _) => line);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        Logged?.Invoke(formatter(state, exception));
        if (logLevel >= LogLevel.Information)
        {
            Lines.Enqueue(formatter(state, exception));
        }
        if (logLevel == LogLevel.Warning)
        {
            Warnings.Enqueue(formatter(state, exception));
        }
        try
        {
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{DateTime.Now:HH:mm:ss.fff} {logLevel} {formatter(state, exception)} {exception}"
            );
        }
        catch (InvalidOperationException)
        {
            // The test has ended.
        }
    }
}
