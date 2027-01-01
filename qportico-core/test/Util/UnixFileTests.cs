using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

/// <summary>Who gets access to what the program creates on Linux and macOS.</summary>
public sealed class UnixFileTests : IDisposable
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// A list that the folder passes on gives nobody access: the mode of the file is its bound.
    /// </summary>
    [Fact]
    public async Task On_Linux_a_list_of_the_folder_has_no_effect_on_a_new_file()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses setfacl of Linux.");
        Assert.SkipUnless(File.Exists("/usr/bin/setfacl"), "No setfacl.");
        await UnixMode.SkipUnlessListsAreKeptAsync(_folder.Path);
        await ChildTest.OutputAsync("setfacl", ["-d", "-m", "u:65534:r", _folder.Path]);
        var path = _folder.File("new");

        Create(path);

        var list = await ChildTest.OutputAsync("getfacl", ["-cn", path]);
        Assert.Contains("user:65534:r", list, StringComparison.Ordinal);
        Assert.Contains("mask::---", list, StringComparison.Ordinal);
        Assert.Equal(OwnerOnly, UnixMode.Of(path));
    }

    /// <summary>The entries of the folder count beside the mode there.</summary>
    [Fact]
    public async Task On_macOS_no_list_is_inherited()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses chmod +a of macOS.");
        await UnixMode.SkipUnlessListsAreKeptAsync(_folder.Path);
        var shared = Directory.CreateDirectory(_folder.File("shared")).FullName;
        await ChildTest.OutputAsync(
            "chmod",
            ["+a", "guest allow read,file_inherit,directory_inherit", shared]
        );
        var file = Path.Combine(shared, "new");
        var folder = Path.Combine(shared, "a", "b");

        Create(file);
        OsTraits.Current.CreateOwnerOnlyFolder(folder);

        Assert.Contains("guest", await ListAsync(shared), StringComparison.Ordinal);
        foreach (var path in (string[])[file, Path.GetDirectoryName(folder)!, folder])
        {
            Assert.DoesNotContain("guest", await ListAsync(path), StringComparison.Ordinal);
        }

        OsTraits.Current.MakeOwnerOnly(shared);
        Assert.DoesNotContain("guest", await ListAsync(shared), StringComparison.Ordinal);

        static Task<string> ListAsync(string path) => ChildTest.OutputAsync("ls", ["-lde", path]);
    }

    [Fact]
    public void A_folder_that_is_open_to_others_is_closed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has the list.");
        UnixMode.SkipUnlessKept(_folder.Path);
        var folder = Directory.CreateDirectory(_folder.File("shared")).FullName;
        UnixMode.Set(folder, OwnerOnly | UnixFileMode.UserExecute | UnixFileMode.OtherRead);

        OsTraits.Current.MakeOwnerOnly(folder);

        Assert.Equal(OwnerOnly | UnixFileMode.UserExecute, UnixMode.Of(folder));
    }

    /// <summary>One call for all would give the mode to the last folder only.</summary>
    [Fact]
    public void Every_missing_folder_is_for_the_account_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "WindowsAccessTests has the list.");
        UnixMode.SkipUnlessKept(_folder.Path);
        const UnixFileMode wide = OwnerOnly | UnixFileMode.UserExecute | UnixFileMode.OtherRead;
        UnixMode.Set(_folder.Path, wide);

        OsTraits.Current.CreateOwnerOnlyFolder(_folder.File("a", "b", "c"));

        Assert.Equal(wide, UnixMode.Of(_folder.Path));
        Assert.All(
            new[] { _folder.File("a"), _folder.File("a", "b"), _folder.File("a", "b", "c") },
            path => Assert.Equal(OwnerOnly | UnixFileMode.UserExecute, UnixMode.Of(path))
        );
    }

    /// <summary>A loop over the parents of a relative path would find no end.</summary>
    [Fact]
    public void A_relative_folder_is_made_below_the_current_one()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes them in one call.");
        var path = Path.GetRelativePath(Environment.CurrentDirectory, _folder.File("a", "b"));

        OsTraits.Current.CreateOwnerOnlyFolder(path);

        Assert.True(Directory.Exists(_folder.File("a", "b")));
    }

    private static void Create(string path) =>
        OsTraits
            .Current.OpenOwnerOnly(
                path,
                new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }
            )
            .Dispose();
}
