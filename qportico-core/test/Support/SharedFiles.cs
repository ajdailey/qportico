using System.Security.AccessControl;
using System.Security.Principal;

namespace QPortico.Testing;

/// <summary>Files that other accounts can read, whatever the rights of their folder are.</summary>
internal static class SharedFiles
{
    /// <summary>Lets every user of the computer read a file.</summary>
    internal static void LetOthersRead(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.OtherRead);
            return;
        }
        var file = new FileInfo(path);
        var security = file.GetAccessControl();
        security.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read,
                AccessControlType.Allow
            )
        );
        file.SetAccessControl(security);
    }
}
