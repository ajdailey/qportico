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

    /// <summary>An open for writing waits for a reader otherwise.</summary>
    [Fact]
    public async Task A_pipe_with_the_name_of_the_log_holds_nothing_up()
    {
        SpecialFiles.SkipOnWindows();
        var pipe = _folder.File("qportico.log");
        await SpecialFiles.MakePipeAsync(pipe);
        var file = Create();

        var path = await Task.Run(file.Open, TestContext.Current.CancellationToken).Bounded();

        file.Close();
        Assert.NotEqual(pipe, path);
    }

    /// <summary>An account that can write to the log folder could have put the link there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_link_out_of_the_folder_is_not_written_through(bool exists)
    {
        using var outside = new TemporaryFolder();
        var target = outside.File("target");
        if (exists)
        {
            File.WriteAllText(target, "theirs");
        }
        Links.ToFile(_folder.File("qportico.log"), target);
        var file = Create();

        var path = file.Open();
        file.Write("ours");
        file.Close();

        // The log has another name, as beside one that is in use.
        Assert.Equal(["ours"], File.ReadAllLines(path));
        Assert.Equal(exists, File.Exists(target));
        if (exists)
        {
            Assert.Equal("theirs", File.ReadAllText(target));
        }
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
    public void A_link_under_the_name_of_a_second_log_file_is_not_followed_out()
    {
        var logs = Directory.CreateDirectory(_folder.File("logs")).FullName;
        var victim = _folder.File("victim");
        File.WriteAllText(victim, "old");
        Links.ToFile(Path.Combine(logs, $"qportico-{Environment.ProcessId}.log"), victim);
        var first = new LogFile(logs, OsTraits.Current);
        first.Open();
        try
        {
            Assert.Throws<IOException>(() => new LogFile(logs, OsTraits.Current).Open());
        }
        finally
        {
            first.Close();
        }

        Assert.Equal("old", File.ReadAllText(victim));
    }

    /// <summary>The name is free for a moment when a full file moves aside.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_link_that_comes_when_the_file_moves_aside_is_not_written_through(bool exists)
    {
        var logs = _folder.File("logs");
        var victim = _folder.File("victim");
        if (exists)
        {
            File.WriteAllText(victim, "old");
        }
        var file = new LogFile(logs, new LinkingTraits(victim), maxBytes: 10);
        var path = file.Open();
        file.Write("12345678");

        file.Write("next");

        Assert.False(file.IsOpen);
        Assert.Equal(["12345678"], File.ReadAllLines(path + ".1"));
        Assert.Equal(victim, new FileInfo(path).LinkTarget);
        Assert.Equal(exists ? "old" : null, File.Exists(victim) ? File.ReadAllText(victim) : null);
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

    /// <summary>A system on which a link takes each name that a move sets free.</summary>
    private sealed class LinkingTraits(string target) : PassThroughTraits
    {
        public override void MoveFile(string source, string destination, TimeSpan patience)
        {
            base.MoveFile(source, destination, patience);
            Links.ToFile(source, target);
        }
    }
}
