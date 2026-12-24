using System.Text;
using QPortico.Core.Util.Os;

namespace QPortico.Core.IO;

/// <summary>Replaces a file as a whole, so a reader or a crash never meets half of it.</summary>
public static class AtomicFile
{
    /// <summary>
    /// Writes the text to a temporary file in the same folder, then renames it over the target.
    /// </summary>
    /// <param name="path">The file; its folder is created when missing.</param>
    /// <param name="text">The new content, written as UTF-8.</param>
    /// <param name="os">Creates the folder and file for the user's account only.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    public static void Write(string path, string text, OsTraits os)
    {
        os.CreateOwnerOnlyFolder(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
            };
            using (var stream = new FileStream(temporary, os.OwnerOnly(options)))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            os.MoveFile(temporary, path, OsTraits.Patience);
        }
        finally
        {
            os.DeleteFile(temporary, OsTraits.Patience);
        }
    }
}
