using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Logging;

public sealed class LogFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Lines_are_appended_across_openings()
    {
        var file = Create();
        var path = file.Open();
        file.Write("one");
        file.Close();
        file.Write("lost");
        file.Open();
        file.Write("two");
        file.Close();

        Assert.Equal(["one", "two"], File.ReadAllLines(path));
    }

    [Fact]
    public void A_full_file_moves_aside()
    {
        var file = Create(maxBytes: 10);
        var path = file.Open();
        file.Write("12345678");
        file.Write("next");
        file.Close();

        Assert.Equal(["12345678"], File.ReadAllLines(path + ".1"));
        Assert.Equal(["next"], File.ReadAllLines(path));
    }

    [Fact]
    public void A_second_writer_gets_a_file_of_its_own()
    {
        var first = Create();
        var second = Create();

        Assert.EndsWith("qportico.log", first.Open(), StringComparison.Ordinal);
        Assert.EndsWith(
            $"qportico-{Environment.ProcessId}.log",
            second.Open(),
            StringComparison.Ordinal
        );

        first.Close();
        second.Close();
    }

    [Fact]
    public void Opening_deletes_only_old_files_of_other_processes()
    {
        var old = _folder.File("qportico-1.log");
        var recent = _folder.File("qportico-2.log");
        var other = _folder.File("notes.log");
        foreach (var path in new[] { old, recent, other })
        {
            File.WriteAllText(path, "");
        }
        var past = DateTime.UtcNow - LogFile.MaxAge - TimeSpan.FromHours(1);
        File.SetLastWriteTimeUtc(old, past);
        File.SetLastWriteTimeUtc(other, past);

        var file = Create();
        file.Open();
        file.Close();

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void A_crash_file_holds_the_error_and_the_oldest_go()
    {
        for (var i = 0; i < CrashLog.Kept; i++)
        {
            File.WriteAllText(_folder.File($"crash-20200101T00000000{i}Z-1.log"), "");
        }

        var path = CrashLog.Write(
            _folder.Path,
            OsTraits.Current,
            "heading",
            new InvalidOperationException("cause")
        );

        Assert.Contains("cause", File.ReadAllText(path!), StringComparison.Ordinal);
        Assert.Equal(CrashLog.Kept, Directory.GetFiles(_folder.Path, "crash-*").Length);
        Assert.False(File.Exists(_folder.File("crash-20200101T000000000Z-1.log")));
    }

    private LogFile Create(long maxBytes = LogFile.DefaultMaxBytes) =>
        new(_folder.Path, OsTraits.Current, maxBytes);
}
