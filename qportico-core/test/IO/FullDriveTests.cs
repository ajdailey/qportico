using System.Security.Cryptography;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.IO;

/// <summary>
/// A save on a drive that is really full. It runs only when the variable names a folder on a small drive that
/// is there for the test, as it fills the drive.
/// </summary>
public sealed class FullDriveTests : IDisposable
{
    private const string FolderVariable = "QPORTICO_TEST_SMALL_DRIVE";
    private const long _largestDrive = 1L << 30;

    private readonly string _folder;

    public FullDriveTests()
    {
        var root = Environment.GetEnvironmentVariable(FolderVariable);
        // Before anything is created: nothing is disposed after a skip.
        Assert.SkipWhen(string.IsNullOrEmpty(root), $"{FolderVariable} names no folder.");
        var path = Path.GetFullPath(root!);
        Assert.True(
            new DriveInfo(path).TotalSize <= _largestDrive,
            $"{FolderVariable} is on a drive of more than 1 GiB."
        );
        _folder = Path.Combine(path, $"qportico-test-{Guid.NewGuid():N}");
        OsTraits.Current.CreateOwnerOnlyFolder(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_save_that_does_not_fit_leaves_the_old_file()
    {
        var path = Path.Combine(_folder, "settings");
        var rest = Path.Combine(_folder, "rest");
        var large = new string('x', 1 << 20);
        AtomicFile.Write(path, "old", OsTraits.Current);
        Fill(rest);

        var failure = Assert.ThrowsAny<IOException>(() =>
            AtomicFile.Write(path, large, OsTraits.Current)
        );

        Assert.True(OsTraits.Current.IsDiskFull(failure), $"{failure.HResult:X8} {failure}");
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(new[] { rest, path }.Order(), Directory.GetFiles(_folder).Order());

        File.Delete(rest);
        AtomicFile.Write(path, large, OsTraits.Current);
        Assert.Equal(large, File.ReadAllText(path));
    }

    /// <summary>Random bytes, which a drive can neither compress nor leave out.</summary>
    private static void Fill(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 0
        );
        for (var size = 1 << 20; size > 0; )
        {
            try
            {
                file.Write(RandomNumberGenerator.GetBytes(size));
                file.Flush(flushToDisk: true);
            }
            catch (IOException e) when (OsTraits.Current.IsDiskFull(e))
            {
                // What is left takes smaller parts.
                size /= 4;
            }
        }
    }
}
