using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigFilesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_host_is_read_from_the_drive()
    {
        Write("ssh/config", "Include conf.d/*.conf\n");
        Write("ssh/conf.d/b.conf", "User second");
        Write("ssh/conf.d/a.conf", "User first");
        Write("ssh/conf.d/c", "User wrong");

        var config = await HostConfig.ReadAsync(
            new ConfigQuery("x", _folder.Path, "me") { UserFile = _folder.File("ssh", "config") },
            new ConfigFiles(OsTraits.Current),
            TestContext.Current.CancellationToken
        );

        Assert.Equal("first", config.User);
    }

    /// <summary>With the sign between folders of Windows, a set in the path stays a set.</summary>
    [Theory]
    [InlineData('/')]
    [InlineData('\\')]
    public async Task A_set_behind_a_folder_is_read_from_the_drive(char separator)
    {
        Assert.SkipUnless(
            separator == '/' || OperatingSystem.IsWindows(),
            "Only Windows separates folders with a backslash."
        );
        var include = string.Join(separator, "sites", "[b-c]*", "[!x].conf");
        Write("ssh/config", $"Include {include}\n");
        Write("ssh/sites/a1/k.conf", "User wrong");
        Write("ssh/sites/b1/x.conf", "User wrong");
        Write("ssh/sites/c1/k.conf", "User right");

        var config = await HostConfig.ReadAsync(
            new ConfigQuery("x", _folder.Path, "me") { UserFile = _folder.File("ssh", "config") },
            new ConfigFiles(OsTraits.Current),
            TestContext.Current.CancellationToken
        );

        Assert.Equal("right", config.User);
    }

    [Fact]
    public async Task A_missing_file_and_a_folder_say_nothing()
    {
        Assert.Null(await Read(_folder.File("none")));
        Assert.Null(await Read(_folder.File("none", "none")));
        Assert.Null(await Read(_folder.Path));
    }

    [Fact]
    public async Task The_null_device_says_nothing()
    {
        SpecialFiles.SkipOnWindows();
        Links.ToFile(_folder.File("null"), "/dev/null");

        Assert.Null(await Read(_folder.File("null")));
    }

    [Fact]
    public async Task A_pipe_is_refused_at_once()
    {
        SpecialFiles.SkipOnWindows();
        await SpecialFiles.MakePipeAsync(_folder.File("pipe"));

        await CheckAsync(_folder.File("pipe"), ConfigProblem.Unreadable);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_file_is_bounded(int more, bool works)
    {
        var path = Write("a", new string('#', ConfigFiles.Longest + more));

        if (works)
        {
            Assert.Equal(ConfigFiles.Longest, (await Read(path))!.Length);
        }
        else
        {
            await CheckAsync(path, ConfigProblem.TooMuch);
        }
    }

    [Theory]
    [InlineData(OtherWriters.Some, ConfigProblem.OtherWriters)]
    [InlineData(OtherWriters.ForeignOwner, ConfigProblem.ForeignOwner)]
    public async Task A_file_that_others_control_is_not_used(
        OtherWriters writers,
        ConfigProblem expected
    )
    {
        var path = Write("a", "User mock");

        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            new ConfigFiles(new WritersTraits(writers)).ReadAsync(
                path,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal((expected, path), (failure.Problem, failure.Path));
    }

    [Theory]
    [InlineData("600", true)]
    [InlineData("644", true)]
    [InlineData("622", false)]
    [InlineData("602", false)]
    public async Task On_Linux_and_macOS_the_mode_of_the_file_counts(string mode, bool works)
    {
        UnixMode.SkipUnlessKept(_folder.Path);
        var path = Write("a", "User mock");
        UnixMode.Set(path, (UnixFileMode)Convert.ToInt32(mode, 8));

        if (works)
        {
            Assert.Equal("User mock", await Read(path));
        }
        else
        {
            await CheckAsync(path, ConfigProblem.OtherWriters);
        }
    }

    /// <summary>
    /// The list lets another account write, and shows in the mode as a right of the group only, which can be the
    /// owner's own.
    /// </summary>
    [Fact]
    public async Task On_Linux_a_file_that_an_access_list_opens_is_not_used()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has these lists.");
        var path = Write("a", "User mock");
        UnixMode.Set(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        try
        {
            var (code, _, error) = await ChildTest.TryAsync("setfacl", ["-m", "u:nobody:rw", path]);
            Assert.SkipWhen(code != 0, $"No access list here: {error}");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("setfacl is not installed.");
        }

        await CheckAsync(path, ConfigProblem.OtherWriters);

        // Without the right to write in the mode, the list gives none.
        UnixMode.Set(path, (UnixFileMode)Convert.ToInt32("640", 8));
        Assert.Equal("User mock", await Read(path));
    }

    [Fact]
    public void Patterns_name_files_in_order()
    {
        foreach (var name in new[] { "b/2.conf", "b/1.conf", "a/9.conf", "a/x", "a/.h.conf" })
        {
            Write(name, "");
        }
        Write("file", "");

        Assert.Equal(
            [_folder.File("a", "9.conf"), _folder.File("b", "1.conf"), _folder.File("b", "2.conf")],
            Find("*", "?.conf")
        );
        Assert.Equal([_folder.File("a", ".h.conf")], Find("a", ".*.conf"));
        Assert.Equal([_folder.File("a", "9.conf"), _folder.File("a", "x")], Find("a", "*"));
        Assert.Equal(
            [_folder.File("a", "9.conf"), _folder.File("b", "1.conf")],
            Find("[ab]", "[!2-8].conf")
        );
        Assert.Equal([_folder.File("none")], Find("none"));
        Assert.Empty(Find("none", "*"));
        Assert.Empty(Find("file", "*"));
    }

    /// <summary>It can hide the file with the jump host.</summary>
    [Fact]
    public void A_folder_whose_names_cannot_be_read_ends_the_attempt()
    {
        UnixMode.SkipUnlessKept(_folder.Path);
        Write("shut/a", "");
        UnixMode.Set(_folder.File("shut"), UnixFileMode.None);
        try
        {
            var failure = Assert.Throws<ConfigException>(() => Find("shut", "*"));
            Assert.Equal(
                (ConfigProblem.Unreadable, _folder.File("shut")),
                (failure.Problem, failure.Path)
            );
        }
        finally
        {
            UnixMode.Set(
                _folder.File("shut"),
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
    }

    [Fact]
    public async Task Looking_for_names_can_be_canceled()
    {
        Write("a", "");
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        Assert.Throws<OperationCanceledException>(() =>
            new ConfigFiles(OsTraits.Current).Find(_folder.File("*"), cancel.Token)
        );
    }

    [Fact]
    public void Names_looked_at_are_bounded_for_all_patterns_together()
    {
        const int names = 100;
        for (var i = 0; i < names; i++)
        {
            Write($"a/{i}", "");
        }
        var files = new ConfigFiles(OsTraits.Current);
        for (var i = 0; i < ConfigFiles.MostNames / names; i++)
        {
            files.Find(_folder.File("a", "no*"), TestContext.Current.CancellationToken);
        }

        var failure = Assert.Throws<ConfigException>(() =>
            files.Find(_folder.File("a", "no*"), TestContext.Current.CancellationToken)
        );
        Assert.Equal(ConfigProblem.TooMuch, failure.Problem);
    }

    private IReadOnlyList<string> Find(params string[] parts) =>
        new ConfigFiles(OsTraits.Current).Find(
            _folder.File(parts),
            TestContext.Current.CancellationToken
        );

    private string Write(string name, string text)
    {
        var path = _folder.File(name.Split('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static Task<string?> Read(string path) =>
        new ConfigFiles(OsTraits.Current).ReadAsync(path, TestContext.Current.CancellationToken);

    private static async Task CheckAsync(string path, ConfigProblem expected)
    {
        var failure = await Assert.ThrowsAsync<ConfigException>(() => Read(path));

        Assert.Equal(expected, failure.Problem);
    }

    private sealed class WritersTraits(OtherWriters writers) : PassThroughTraits
    {
        public override OtherWriters WritersOf(FileStream file) => writers;
    }
}
