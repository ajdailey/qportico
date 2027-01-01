using System.Net.Sockets;
using QPortico.Core.Util.Os;

namespace QPortico.Testing;

/// <summary>The current system, of which a test changes a part.</summary>
internal abstract class PassThroughTraits : OsTraits
{
    /// <summary>What a file that another program holds gives on this system.</summary>
    internal static IOException Held() =>
        new("mock held file", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : 11);

    public override string ComputerSshFolder => Current.ComputerSshFolder;

    public override StringComparer VariableNames => Current.VariableNames;

    public override uint? UserNumber => Current.UserNumber;

    public override FileShare SingleWriter => Current.SingleWriter;

    public override FileShare Reader => Current.Reader;

    public override IReadOnlyList<string> TerminalFonts => Current.TerminalFonts;

    public override bool HasSshAgent(Func<string, string?> environment) =>
        Current.HasSshAgent(environment);

    public override bool IsOwnPeer(Socket socket) => Current.IsOwnPeer(socket);

    public override string UserSettings(Func<string, string?> environment, string home) => home;

    public override bool IsFileName(string name) => Current.IsFileName(name);

    public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
        Current.OpenExisting(path, access, share);

    public override void RequireRegularFile(FileStream file) => Current.RequireRegularFile(file);

    public override OtherReaders ReadersOf(FileStream file, string path) =>
        Current.ReadersOf(file, path);

    public override OtherWriters WritersOf(FileStream file) => Current.WritersOf(file);

    public override FileStream CreateWithFolderAccess(string path, string replaced) =>
        Current.CreateWithFolderAccess(path, replaced);

    public override bool CanBeHeld(Exception failure) => Current.CanBeHeld(failure);

    public override bool IsDiskFull(Exception failure) => Current.IsDiskFull(failure);

    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Current.MoveFile(source, target, patience);

    public override void MakeOwnerOnly(string path) => Current.MakeOwnerOnly(path);

    public override void KeepHidden(string replaced, string path) =>
        Current.KeepHidden(replaced, path);

    public override void DeleteFile(string path, TimeSpan patience) =>
        Current.DeleteFile(path, patience);

    public override void CreateOwnerOnlyFolder(string path) => Current.CreateOwnerOnlyFolder(path);

    public override bool IsOnNetwork(string path) => Current.IsOnNetwork(path);

    public override bool StoresAccess(string folder) => Current.StoresAccess(folder);

    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
        Current.OpenOwnerOnly(path, options);

    public override bool HasBackslashPaths => Current.HasBackslashPaths;

    public override string? FindProgram(string name, string? folders, out bool isBatch) =>
        Current.FindProgram(name, folders, out isBatch);

    public override LocalProgram StartProgram(ProgramStart start) => Current.StartProgram(start);
}
