using Microsoft.Extensions.Logging;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Logging;

public sealed class LogHubTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly StringWriter _error = new();
    private readonly RecentLog _recent = new();
    private readonly LogFile _file;
    private readonly LogHub _hub;
    private readonly ILogger _log;

    public LogHubTests()
    {
        _file = new LogFile(_folder.File("logs"), OsTraits.Current);
        _hub = new LogHub(_error, LogLevel.Warning, _recent, _file);
        _log = _hub.CreateLogger("QPortico.Core.Sample");
    }

    public void Dispose()
    {
        _hub.Dispose();
        _error.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Each_destination_takes_its_own_levels()
    {
        var path = _file.Open();
        _log.LogDebug("fine");
        _log.LogInformation("normal");
        _log.LogWarning("bad");
        _file.Close();

        Assert.Equal(1, Lines(_error.ToString()));
        Assert.Equal(2, _recent.Snapshot().Count);
        Assert.Equal(3, Lines(File.ReadAllText(path)));
    }

    [Fact]
    public void Debug_is_off_until_the_file_is_open()
    {
        Assert.False(_log.IsEnabled(LogLevel.Debug));
        _file.Open();
        Assert.True(_log.IsEnabled(LogLevel.Debug));
    }

    [Fact]
    public void A_line_holds_time_level_thread_category_and_message()
    {
        var line = LogHub.Format(
            new DateTime(2026, 12, 23, 9, 5, 7, 45),
            LogLevel.Warning,
            12,
            "Sample",
            "one\r\ntwo\u001b[31m",
            null
        );

        Assert.Equal("2026-12-23 09:05:07,045 WARN  [12] Sample - one__two_[31m", line);
    }

    private static int Lines(string text) => text.Count(c => c == '\n');
}
