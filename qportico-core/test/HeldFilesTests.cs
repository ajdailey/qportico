using Microsoft.Win32.SafeHandles;
using QPortico.Core.Util.Os;
using Xunit.Sdk;

namespace QPortico.Core.Tests;

/// <summary>What a test waits for after it has ended a process.</summary>
public sealed class HeldFilesTests : IDisposable
{
    private const string _pathName = "QPORTICO_TEST_HELD_FILE";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>One that this process keeps is a defect of the test, and is named.</summary>
    [Fact]
    public async Task A_file_that_is_open_is_named()
    {
        Directory.CreateDirectory(_folder.File("below"));
        File.WriteAllText(_folder.File("free"), "");
        var path = _folder.File("below", "held");
        File.WriteAllText(path, "");
        await using (OsTraits.Current.OpenExisting(path, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(path, HeldFiles.FirstIn(_folder.Path));
        }

        await HeldFiles.ReleasedAsync(_folder.Path);
    }

    /// <summary>Runs only when named, by the test below, which ends it.</summary>
    [Fact(Explicit = true)]
    public void Holds_a_file()
    {
        var path = Environment.GetEnvironmentVariable(_pathName)!;
        using var held = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        File.WriteAllText(path + ".ready", "");
        using var never = new ManualResetEvent(false);
        never.WaitOne();
    }

    [Fact]
    public async Task A_file_of_a_child_is_held_until_the_child_is_ended()
    {
        var path = _folder.File("held");
        var start = ChildTest.Program(typeof(HeldFilesTests), nameof(Holds_a_file));
        start.Environment[_pathName] = path;
        foreach (var (name, value) in ChildTest.Temporary(_folder.Path))
        {
            start.Environment[name] = value;
        }
        await using (var child = ChildProcess.Start(start))
        {
            await child.Until(Wait.Until(() => File.Exists(path + ".ready")));

            Assert.True(HeldFiles.IsHeld(path));
        }

        await HeldFiles.ReleasedAsync(_folder.Path);
    }

    /// <summary>A stream that is disposed late is a defect too, so there is no wait where none is needed.</summary>
    [Fact]
    public async Task A_file_that_is_closed_late_fails()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The system itself can hold a file there.");
        var path = _folder.File("late");
        await using var held = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );

        var released = HeldFiles.ReleasedAsync(_folder.Path);

        Assert.True(released.IsCompleted);
        Assert.Contains(
            path,
            (await Assert.ThrowsAsync<FailException>(() => released)).Message,
            StringComparison.Ordinal
        );
    }

    /// <summary>An open file without a lock, a deleted one included.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_without_a_lock_is_named_on_Linux(bool isDeleted)
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only there the system lists what a process has open."
        );
        var path = _folder.File("held");
        File.WriteAllText(path, "");
        using (new PlainOpen().Open(path))
        {
            if (isDeleted)
            {
                File.Delete(path);
            }

            Assert.StartsWith(path, HeldFiles.FirstIn(_folder.Path), StringComparison.Ordinal);
        }

        Assert.Null(HeldFiles.FirstIn(_folder.Path));
    }

    /// <summary>Every open of .NET takes a lock.</summary>
    private sealed class PlainOpen : LinuxFile
    {
        internal SafeFileHandle Open(string path) => OpenHandle(path);
    }
}
