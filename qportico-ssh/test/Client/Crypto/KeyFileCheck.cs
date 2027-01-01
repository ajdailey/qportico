namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>
/// Checks after the last test of a class that Windows has written no private key to a file of the account, which it
/// does for a certificate loaded with its key. Other systems have no such folder.
/// </summary>
public sealed class KeyFileCheck : IDisposable
{
    private readonly HashSet<string> _before = List();

    /// <summary>Names the files without their folder, which xUnit would shorten before the name.</summary>
    public void Dispose() => Assert.Empty(List().Except(_before).Select(Path.GetFileName));

    private static HashSet<string> List()
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folder = Path.Combine(data, "Microsoft", "Crypto");
        return OperatingSystem.IsWindows() && Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)]
            : [];
    }
}
