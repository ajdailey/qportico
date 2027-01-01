using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

/// <summary>Where a program is looked for.</summary>
public sealed class FindProgramTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly string _first;
    private readonly string _second;

    public FindProgramTests() => (_first, _second) = (Folder("first"), Folder("second"));

    public void Dispose() => _folder.Dispose();

    private string Folder(string name) => Directory.CreateDirectory(_folder.File(name)).FullName;

    private string Both => string.Join(Path.PathSeparator, _first, _second);

    private static string Add(string folder, string name, bool runs = true)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "");
        if (!OperatingSystem.IsWindows())
        {
            UnixMode.Set(
                path,
                UnixFileMode.UserRead | (runs ? UnixFileMode.UserExecute : UnixFileMode.None)
            );
        }
        return path;
    }

    private static string? Find(OsTraits os, string name, string? folders) =>
        os.FindProgram(name, folders, out _);

    [Fact]
    public void The_first_folder_with_a_program_wins()
    {
        UnixMode.SkipUnlessKept(_folder.Path);
        var os = new LinuxTraits();
        var second = Add(_second, "mock");
        Assert.Equal(second, Find(os, "mock", Both));

        var first = Add(_first, "mock", runs: false);
        Assert.Equal(second, Find(os, "mock", Both));
        Assert.Null(Find(os, first, Both));

        UnixMode.Set(first, UnixFileMode.UserExecute);
        Assert.Equal(first, Find(os, "mock", Both));
        Assert.Equal(second, Find(os, second, null));
    }

    /// <summary>The current folder can be anyone's.</summary>
    [Fact]
    public void Nothing_depends_on_the_current_folder()
    {
        var name = OperatingSystem.IsWindows() ? "mock.exe" : "mock";
        var full = Add(_first, name);
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, full);
        var folder = Path.GetDirectoryName(relative)!;

        foreach (var folders in new[] { Path.IsPathRooted(folder) ? ".." : folder, "", ".", null })
        {
            Assert.Null(Find(OsTraits.Current, name, folders));
        }
        // On Windows the temporary folder can be on another drive, which no relative path leads to.
        if (!Path.IsPathRooted(relative))
        {
            Assert.Null(Find(OsTraits.Current, relative, _first));
        }
        Assert.Null(Find(OsTraits.Current, Path.Combine(".", name), _first));
        Assert.Equal(full, Find(OsTraits.Current, name, _first));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("first")]
    public void What_is_no_program_is_not_found(string name) =>
        Assert.Null(Find(OsTraits.Current, name, _folder.Path));

    /// <summary>Runs on every system, because the rule is about names.</summary>
    [Fact]
    public void Windows_takes_no_batch_file()
    {
        var os = new WindowsTraits();
        Add(_first, "mock.cmd");
        Add(_first, "other.bat");
        var exe = Add(_second, "mock.exe");

        Assert.Null(os.FindProgram("mock", Both, out var isBatch));
        Assert.True(isBatch);
        Assert.Null(os.FindProgram("mock.cmd", Both, out isBatch));
        Assert.True(isBatch);
        Assert.Null(os.FindProgram(Path.Combine(_first, "other.bat"), null, out isBatch));
        Assert.True(isBatch);
        Assert.Equal(exe, os.FindProgram("mock.exe", Both, out isBatch));
        Assert.False(isBatch);
        Assert.Equal(exe, os.FindProgram("mock", _second, out _));
        Assert.Null(os.FindProgram("missing", Both, out isBatch));
        Assert.False(isBatch);
    }

    [Theory]
    [InlineData("mock.txt")]
    [InlineData("mock.ps1")]
    [InlineData("mock")]
    public void Windows_takes_only_what_the_system_starts(string name)
    {
        Add(_first, name);

        Assert.Null(new WindowsTraits().FindProgram(name, _first, out var isBatch));
        Assert.False(isBatch);
    }
}
