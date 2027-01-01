using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

public sealed class RegularFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_file_is_opened_at_its_start()
    {
        var path = _folder.File("caf\u00e9 key");
        File.WriteAllText(path, "one");

        using var file = OsTraits.Current.OpenExisting(
            path,
            FileAccess.Read,
            OsTraits.Current.Reader
        );

        Assert.Equal((3, true, false), (file.Length, file.CanSeek, file.CanWrite));
        Assert.Equal('o', file.ReadByte());
        OsTraits.Current.RequireRegularFile(file);
    }

    [Fact]
    public void A_link_to_a_file_is_fine()
    {
        File.WriteAllText(_folder.File("a"), "one");
        Links.ToFile(_folder.File("b"), _folder.File("a"));

        using var file = OsTraits.Current.OpenExisting(
            _folder.File("b"),
            FileAccess.Read,
            OsTraits.Current.Reader
        );

        Assert.Equal('o', file.ReadByte());
    }

    [Fact]
    public void A_missing_file_is_reported_as_one()
    {
        File.WriteAllText(_folder.File("a"), "one");

        Assert.Throws<FileNotFoundException>(() => Open(_folder.File("b")));
        Assert.ThrowsAny<Exception>(() => Open(_folder.File("a") + "\0b"));
    }

    [Fact]
    public void A_file_without_the_right_is_reported_as_one()
    {
        SpecialFiles.SkipOnWindows();
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "root may read every file");
        var path = _folder.File("a");
        File.WriteAllText(path, "one");
        SetMode(path, UnixFileMode.UserWrite);

        Assert.Throws<UnauthorizedAccessException>(() => Open(path));
    }

    /// <summary>A plain open of the pipe would wait for good.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pipe_is_refused_at_once(bool byLink)
    {
        SpecialFiles.SkipOnWindows();
        var path = _folder.File("pipe");
        await SpecialFiles.MakePipeAsync(path);
        if (byLink)
        {
            Links.ToFile(_folder.File("link"), path);
            path = _folder.File("link");
        }

        Assert.Throws<NotAFileException>(() => Open(path));
    }

    [Fact]
    public void A_socket_a_device_and_a_folder_are_refused()
    {
        SpecialFiles.SkipOnWindows();
        using var socket = SpecialFiles.MakeSocket(_folder.File("socket"));

        Assert.Throws<NotAFileException>(() => Open(_folder.File("socket")));
        Assert.False(Refused("/dev/zero").IsNullDevice);
        Assert.Throws<UnauthorizedAccessException>(() => Open(_folder.Path));
    }

    [Fact]
    public void The_null_device_is_refused_and_named()
    {
        Assert.True(Refused(SpecialFiles.NullDevice).IsNullDevice);
        using var open = new FileStream(
            SpecialFiles.NullDevice,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.ReadWrite
        );
        var e = Assert.Throws<NotAFileException>(() => OsTraits.Current.RequireRegularFile(open));
        Assert.True(e.IsNullDevice);
    }

    [Fact]
    public void A_link_to_the_null_device_is_told_by_what_is_open()
    {
        SpecialFiles.SkipOnWindows();
        Links.ToFile(_folder.File("link"), SpecialFiles.NullDevice);
        // The name alone means nothing.
        File.WriteAllText(_folder.File("null"), "one");

        Assert.True(Refused(_folder.File("link")).IsNullDevice);
        Open(_folder.File("null"));
    }

    [Fact]
    public void An_open_device_is_refused_too()
    {
        SpecialFiles.SkipOnWindows();
        using var device = File.OpenRead("/dev/zero");

        Assert.Throws<NotAFileException>(() => OsTraits.Current.RequireRegularFile(device));
    }

    /// <summary>The single writer of another .NET program keeps a reader out, as with .NET's own call.</summary>
    [Fact]
    public void On_Linux_and_macOS_a_file_with_a_single_writer_is_held()
    {
        SpecialFiles.SkipOnWindows();
        var os = OsTraits.Current;
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.ReadWrite,
            Share = os.SingleWriter,
        };
        using (os.OpenOwnerOnly(_folder.File("a"), options))
        {
            var failure = Assert.Throws<IOException>(() => Open(_folder.File("a")));
            Assert.True(os.CanBeHeld(failure));
        }

        Open(_folder.File("a"));
    }

    [Theory]
    [InlineData("600", "ext4", OtherReaders.None)]
    [InlineData("700", "vfat", OtherReaders.None)]
    [InlineData("640", "ext4", OtherReaders.Some)]
    [InlineData("620", "ext4", OtherReaders.Some)]
    [InlineData("610", "ext4", OtherReaders.Some)]
    [InlineData("604", "apfs", OtherReaders.Some)]
    [InlineData("602", "ext4", OtherReaders.Some)]
    [InlineData("601", "ext4", OtherReaders.Some)]
    [InlineData("644", "fuse.sshfs", OtherReaders.Some)]
    [InlineData("755", "vfat", OtherReaders.Unknown)]
    [InlineData("777", "9p", OtherReaders.Unknown)]
    [InlineData("777", "FUSEBLK", OtherReaders.Unknown)]
    public void Any_right_of_the_group_or_others_counts(
        string mode,
        string fileSystem,
        OtherReaders expected
    ) =>
        Assert.Equal(
            expected,
            UnixTraits.ReadersOf((UnixFileMode)Convert.ToInt32(mode, 8), fileSystem)
        );

    /// <summary>The rights of the open file count, not those of what the path leads to later.</summary>
    [Fact]
    public void On_Linux_and_macOS_the_rights_are_those_of_the_open_file()
    {
        SpecialFiles.SkipOnWindows();
        var path = _folder.File("a");
        File.WriteAllText(path, "one");
        SetMode(path, UnixFileMode.UserRead | UnixFileMode.OtherRead);
        var os = OsTraits.Current;
        using var file = os.OpenExisting(path, FileAccess.Read, OsTraits.Current.Reader);
        File.WriteAllText(_folder.File("b"), "two");
        SetMode(_folder.File("b"), UnixFileMode.UserRead);
        os.MoveFile(_folder.File("b"), path, TimeSpan.Zero);
        using var other = os.OpenExisting(path, FileAccess.Read, OsTraits.Current.Reader);

        Assert.Equal(OtherReaders.Some, os.ReadersOf(file, path));
        Assert.Equal(OtherReaders.None, os.ReadersOf(other, path));
    }

    [Theory]
    [InlineData("600", 1000u, 1000u, OtherWriters.None)]
    [InlineData("644", 1000u, 20u, OtherWriters.None)]
    [InlineData("644", 0u, 0u, OtherWriters.None)]
    [InlineData("664", 1000u, 1000u, OtherWriters.None)]
    [InlineData("664", 1000u, 100u, OtherWriters.Some)]
    [InlineData("664", 0u, 1000u, OtherWriters.Some)]
    [InlineData("620", 1000u, 100u, OtherWriters.Some)]
    [InlineData("602", 1000u, 1000u, OtherWriters.Some)]
    [InlineData("600", 1001u, 1000u, OtherWriters.ForeignOwner)]
    [InlineData("666", 1001u, 1001u, OtherWriters.ForeignOwner)]
    public void Whoever_may_change_a_file_is_found(
        string mode,
        uint owner,
        uint group,
        OtherWriters expected
    ) =>
        Assert.Equal(
            expected,
            UnixTraits.WritersOf(
                new UnixStatus(
                    0x8000 | Convert.ToInt32(mode, 8),
                    IsNullDevice: false,
                    owner,
                    group,
                    Device: 1
                ),
                account: 1000
            )
        );

    /// <summary>The numbers of owner and group come from the system, at places of their own.</summary>
    [Fact]
    public void On_Linux_and_macOS_the_owner_of_an_open_file_is_found()
    {
        SpecialFiles.SkipOnWindows();
        var os = OsTraits.Current;
        var path = _folder.File("a");
        File.WriteAllText(path, "one");
        SetMode(path, UnixFileMode.UserRead | UnixFileMode.OtherWrite);
        using var file = os.OpenExisting(path, FileAccess.Read, os.Reader);
        // Everyone may read it, and it is root's.
        using var root = os.OpenExisting("/etc/hosts", FileAccess.Read, os.Reader);

        Assert.Equal(OtherWriters.Some, os.WritersOf(file));
        Assert.Equal(OtherWriters.None, os.WritersOf(root));
    }

    /// <summary>Only this account and root can be at the other end of the user's agent.</summary>
    [Theory]
    [InlineData(1000u, 1000u, true)]
    [InlineData(0u, 1000u, true)]
    [InlineData(1001u, 1000u, false)]
    [InlineData(65534u, 1000u, false)]
    [InlineData(1000u, 0u, false)]
    public void Another_account_is_no_own_peer(uint peer, uint account, bool expected) =>
        Assert.Equal(expected, UnixTraits.IsTrusted(peer, account));

    [Fact]
    public async Task The_account_at_the_other_end_of_a_socket_is_found()
    {
        SpecialFiles.SkipOnWindows();
        using var listener = SpecialFiles.MakeSocket(_folder.File("socket"));
        listener.Listen();
        using var near = new Socket(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified
        );
        var os = OsTraits.Current;
        await near.ConnectAsync(
            new UnixDomainSocketEndPoint(_folder.File("socket")),
            CancellationToken.None
        );

        Assert.True(os.IsOwnPeer(near));
    }

    private static NotAFileException Refused(string path) =>
        Assert.Throws<NotAFileException>(() => Open(path));

    private static void Open(string path) =>
        OsTraits.Current.OpenExisting(path, FileAccess.Read, OsTraits.Current.Reader).Dispose();

    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "The tests that call it are skipped on Windows."
    )]
    private static void SetMode(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);
}
