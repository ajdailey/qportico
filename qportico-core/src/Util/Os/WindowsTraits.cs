using System.Diagnostics;

namespace QPortico.Core.Util.Os;

/// <summary>Windows: the roaming application data folder.</summary>
public sealed class WindowsTraits : OsTraits
{
    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var appData = environment("APPDATA");
        var root = string.IsNullOrEmpty(appData)
            ? Path.Combine(home, "AppData", "Roaming")
            : appData;
        return Path.Combine(root, "QPortico");
    }

    /// <inheritdoc/>
    public override FileShare SingleWriter => FileShare.Read;

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Retry(() => File.Move(source, target, overwrite: true), patience);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) =>
        Retry(() => File.Delete(path), patience);

    /// <summary>Creates the folder; it inherits the access list of the user's profile.</summary>
    /// <param name="path">The folder.</param>
    public override void CreateOwnerOnlyFolder(string path) => Directory.CreateDirectory(path);

    /// <summary>Returns the options as given; a file inherits its folder's access list.</summary>
    /// <param name="options">The options.</param>
    public override FileStreamOptions OwnerOnly(FileStreamOptions options) => options;

    /// <summary>
    /// Repeats an operation that a scanner, an indexer or a program about to end can block by
    /// holding the file. A held file reports either exception; a missing one does not come back.
    /// </summary>
    private static void Retry(Action operation, TimeSpan patience)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException
                    && e is not (FileNotFoundException or DirectoryNotFoundException)
                    && Stopwatch.GetElapsedTime(start) < patience
                )
            {
                Thread.Sleep(20);
            }
        }
    }
}
