using System.Globalization;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Logging;

/// <summary>Writes the error that ends the program to its own file.</summary>
public static class CrashLog
{
    /// <summary>The number of crash files kept.</summary>
    public const int Kept = 10;

    /// <summary>
    /// Writes <c>crash-&lt;UTC time&gt;-&lt;pid&gt;.log</c> and deletes all but the newest files.
    /// </summary>
    /// <param name="folder">The log folder; created when missing.</param>
    /// <param name="os">Creates the folder and file for the user's account only.</param>
    /// <param name="heading">The first line, such as the program's version.</param>
    /// <param name="error">The error.</param>
    /// <returns>The file, or null when it cannot be written.</returns>
    public static string? Write(string folder, OsTraits os, string heading, object error)
    {
        try
        {
            os.CreateOwnerOnlyFolder(folder);
            var time = DateTime.UtcNow.ToString(
                "yyyyMMdd'T'HHmmssfff'Z'",
                CultureInfo.InvariantCulture
            );
            var path = Path.Combine(folder, $"crash-{time}-{Environment.ProcessId}.log");
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
            };
            using (var writer = new StreamWriter(path, os.OwnerOnly(options)))
            {
                writer.WriteLine(heading);
                writer.WriteLine(error);
            }
            var old = Directory
                .EnumerateFiles(folder, "crash-*.log")
                .OrderDescending(StringComparer.Ordinal)
                .Skip(Kept);
            foreach (var file in old)
            {
                os.DeleteFile(file, TimeSpan.Zero);
            }
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
