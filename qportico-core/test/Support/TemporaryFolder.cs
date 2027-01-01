using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.Testing;

/// <summary>A folder for this account only, deleted with its contents after the test.</summary>
/// <remarks>
/// On Windows a new file gets the rights of its folder. The system's temporary folder can let other accounts
/// read, and a private key in it then gives a warning.
/// </remarks>
internal sealed class TemporaryFolder : IDisposable
{
    internal TemporaryFolder() => OsTraits.Current.CreateOwnerOnlyFolder(Path);

    /// <summary>
    /// Without links, as the program sees it: on macOS the folder for temporary files is behind one.
    /// </summary>
    internal string Path { get; } =
        System.IO.Path.Combine(
            SafePath.FollowLinks(System.IO.Path.GetTempPath()),
            $"qportico-test-{Guid.NewGuid().ToString("N")[..12]}"
        );

    /// <summary>
    /// Deletes the folder. On Windows this fails while the test left a file open, which is a
    /// defect to fix, so nothing is retried or swallowed.
    /// </summary>
    public void Dispose() => Directory.Delete(Path, recursive: true);

    internal string File(params string[] names) => System.IO.Path.Combine([Path, .. names]);
}
