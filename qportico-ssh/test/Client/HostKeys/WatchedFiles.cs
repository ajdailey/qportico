using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The files of the running system, with a hook before a known-hosts file is opened.</summary>
internal sealed class WatchedFiles : PassThroughTraits
{
    /// <summary>Called before each try to read; can fail as the system does.</summary>
    internal Action Reading { get; init; } = () => { };

    /// <summary>Called before a file is opened to append to it; can fail as the system does.</summary>
    internal Action Appending { get; init; } = () => { };

    /// <summary>
    /// How many writes store only half of their bytes, as when another program writes over the rest.
    /// </summary>
    internal int BrokenWrites { get; init; }

    /// <summary>The answer in place of the system's.</summary>
    internal OtherReaders? Readers { get; init; }

    /// <summary>The account at the other end of a socket, in place of the system's answer.</summary>
    internal bool? OwnPeer { get; init; }

    public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
    {
        Reading();
        return base.OpenExisting(path, access, share);
    }

    public override OtherReaders ReadersOf(FileStream file, string path) =>
        Readers ?? base.ReadersOf(file, path);

    public override bool IsOwnPeer(System.Net.Sockets.Socket socket) =>
        OwnPeer ?? base.IsOwnPeer(socket);

    public override bool HasSshAgent(Func<string, string?> environment) => false;

    public override void MoveFile(string source, string target, TimeSpan patience) =>
        throw new NotSupportedException("Nothing replaces a known-hosts file.");

    public override void DeleteFile(string path, TimeSpan patience) =>
        throw new NotSupportedException("Nothing deletes a known-hosts file.");

    public override FileStream CreateWithFolderAccess(string path, string replaced) =>
        throw new NotSupportedException("A known-hosts file is no document of the user.");

    public override void CreateOwnerOnlyFolder(string path)
    {
        Appending();
        base.CreateOwnerOnlyFolder(path);
    }

    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        Assert.Equal(SingleWriter, options.Share);
        return BrokenWrites == 0
            ? base.OpenOwnerOnly(path, options)
            : new BrokenFile(path, options, BrokenWrites);
    }

    private sealed class BrokenFile(string path, FileStreamOptions options, int broken)
        : FileStream(path, options)
    {
        private int _writes;

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) =>
            base.WriteAsync(
                ++_writes <= broken ? buffer[..(buffer.Length / 2)] : buffer,
                cancellationToken
            );
    }
}
