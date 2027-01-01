using System.Globalization;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigIncludeTests
{
    private static string Beside(string name) =>
        Path.Combine(Path.GetDirectoryName(MockConfig.UserFile)!, name);

    /// <summary>A block of the included file ends with it.</summary>
    [Fact]
    public async Task An_include_stands_in_place_of_its_line()
    {
        var files = MockConfig.With("Host x", "Include a", "Port 88");
        files.Texts[Beside("a")] = "User inside\nHost y\nPort 77";

        var config = await files.ReadAsync(MockConfig.Query());

        Assert.Equal(("inside", 88), (config.User, config.Port));
    }

    [Fact]
    public async Task An_include_in_a_block_for_another_host_sets_nothing()
    {
        var files = MockConfig.With("Host y", "Include a", "Host *", "Include %h ${MOCK} b*");
        files.Texts[Beside("a")] = "User wrong";
        files.Texts[Beside("b2")] = "User second";
        files.Texts[Beside("b1")] = "User first";

        var config = await files.ReadAsync(
            MockConfig.Query() with
            {
                Environment = new Dictionary<string, string> { ["MOCK"] = "variable" },
            }
        );

        Assert.Equal("first", config.User);
        Assert.Equal(
            [
                MockConfig.UserFile,
                Beside("a"),
                Beside("x"),
                Beside("variable"),
                Beside("b1"),
                Beside("b2"),
            ],
            files.Read
        );
    }

    /// <summary>In the second reading <c>Host</c> compares the name from <c>Hostname</c>, so the jump host counts.</summary>
    [Theory]
    [InlineData("Match final host nothing", true)]
    [InlineData("Host nothing\nInclude b", true)]
    [InlineData("Match host nothing", false)]
    public async Task A_final_block_counts_in_the_files_of_a_block_for_another_host(
        string text,
        bool hasJump
    )
    {
        var files = MockConfig.With(
            "Host x",
            "Hostname x.corp",
            "Host *.corp",
            "ProxyJump gate",
            "Host other",
            "Include a"
        );
        files.Texts[Beside("a")] = text;
        files.Texts[Beside("b")] = "Match final";

        Assert.Equal(hasJump, (await files.ReadAsync(MockConfig.Query())).Jumps is not null);
    }

    /// <summary>Such a file is only looked through for a <c>final</c>.</summary>
    [Fact]
    public async Task Nothing_else_counts_in_the_files_of_a_block_for_another_host()
    {
        var files = MockConfig.With("Host other", "Include a", "Match exec mock", "Include b");
        files.Texts[Beside("a")] =
            "User wrong\nPort zero\nMockKeyword 1\nHost x\nUser wrong\nMatch exec mock\nMatch all\nUser wrong";
        files.Texts[Beside("b")] = "Match final\nUser wrong\nMatch exec mock\nUser wrong";

        var config = await files.ReadAsync(MockConfig.Query());

        Assert.Null(config.User);
        Assert.Equal(3, Assert.Single(config.Notes).Source.Line);
    }

    [Theory]
    [InlineData("Include config", ConfigProblem.TooMuch)]
    [InlineData("Include a[", ConfigProblem.Damaged)]
    [InlineData("Include a\nInclude a", ConfigProblem.TooMuch)]
    public async Task The_bounds_hold_in_a_block_for_another_host(
        string lines,
        ConfigProblem expected
    )
    {
        var files = MockConfig.With("Host other", lines);
        files.Texts[Beside("a")] = string.Join(
            '\n',
            Enumerable.Repeat("Compression yes", ConfigReader.MostLines / 2)
        );

        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            files.ReadAsync(MockConfig.Query())
        );

        Assert.Equal(expected, failure.Problem);
    }

    /// <summary>To read it in another way than OpenSSH could leave out a jump host.</summary>
    [Theory]
    [InlineData("conf.d/[[:alpha:]]*")]
    [InlineData("conf.d/[a[.b.]]*")]
    [InlineData("conf.d/[a-[=b=]]*")]
    [InlineData("conf.d/[a")]
    [InlineData("conf.d/[!]")]
    [InlineData("conf.d/[]")]
    [InlineData("[a/b]*")]
    [InlineData("conf.d/a\\*", true)]
    [InlineData("conf\\.d/a", true)]
    public async Task A_pattern_that_is_not_supported_ends_the_attempt(
        string pattern,
        bool isPathOnWindows = false
    )
    {
        Assert.SkipWhen(
            isPathOnWindows && OperatingSystem.IsWindows(),
            "A backslash separates folders there."
        );
        var failure = await MockConfig.FailAsync("# mock", $"Include {pattern}");

        Assert.Equal(
            (ConfigProblem.Damaged, MockConfig.UserFile, 2),
            (failure.Problem, failure.Path, failure.Line)
        );
    }

    [Fact]
    public async Task The_computers_file_has_its_own_folder_and_a_mark_in_its_notes()
    {
        var files = new MockConfig { Texts = { [MockConfig.SystemFile] = "Include a" } };
        files.Texts[Path.Combine(Path.GetDirectoryName(MockConfig.SystemFile)!, "a")] = "Mock 1";

        var config = await files.ReadAsync(
            MockConfig.Query() with
            {
                SystemFile = MockConfig.SystemFile,
            }
        );

        Assert.True(Assert.Single(config.Notes).Source.IsSystem);
    }

    [Theory]
    [InlineData(ConfigReader.Deepest, true)]
    [InlineData(ConfigReader.Deepest + 1, false)]
    public async Task Includes_can_be_sixteen_deep(int depth, bool works)
    {
        var files = MockConfig.With("Include d1");
        for (var i = 1; i < depth; i++)
        {
            files.Texts[Beside($"d{i}")] = $"Include d{i + 1}";
        }
        files.Texts[Beside($"d{depth}")] = "User deep";

        await CheckAsync(files, works, config => Assert.Equal("deep", config.User));
    }

    [Fact]
    public async Task A_file_that_includes_itself_ends()
    {
        var failure = await MockConfig.FailAsync("Include config config");

        Assert.Equal(ConfigProblem.TooMuch, failure.Problem);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_number_of_files_is_bounded(int more, bool works)
    {
        var files = MockConfig.With("Include f*");
        for (var i = 0; i < ConfigReader.MostFiles - 1 + more; i++)
        {
            files.Texts[Beside($"f{i}")] = "";
        }

        await CheckAsync(files, works, _ => { });
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_text_of_all_files_is_bounded(int more, bool works)
    {
        const string start = "Include b*\n";
        var files = MockConfig.With(start);
        var left = ConfigReader.MostText - start.Length;
        var line = new string('#', ConfigText.LongestLine - 1) + '\n';
        for (var i = 0; left > 0; i++)
        {
            var part = Math.Min(left, 60 * line.Length);
            left -= part;
            files.Texts[Beside($"b{i}")] = string.Concat(Enumerable.Repeat(line, 60))[..part];
        }
        files.Texts[Beside("b0")] += new string('\n', more);

        await CheckAsync(files, works, _ => { });
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public Task The_number_of_lines_is_bounded(int more, bool works) =>
        CheckAsync(
            MockConfig.With([
                .. Enumerable.Repeat("Compression yes", ConfigReader.MostLines + more),
            ]),
            works,
            _ => { }
        );

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public Task A_list_is_bounded(int more, bool works) =>
        CheckAsync(
            MockConfig.With([
                .. Enumerable
                    .Range(0, ConfigReader.MostValues + more)
                    .Select(i => $"IdentityFile ~/{i}"),
            ]),
            works,
            config => Assert.Equal(ConfigReader.MostValues, config.IdentityFiles!.Count)
        );

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public Task Variables_are_bounded(int more, bool works) =>
        CheckAsync(
            MockConfig.With(
                "SetEnv "
                    + string.Join(
                        ' ',
                        Enumerable.Range(0, SshTarget.MostVariables + more).Select(i => $"V{i}=1")
                    )
            ),
            works,
            config => Assert.Equal(SshTarget.MostVariables, config.Variables.Count)
        );

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_length_of_a_value_is_bounded(int more, bool works)
    {
        var length = ConfigTokens.Longest + more;
        var files = MockConfig.With("RemoteCommand ${MOCK}");
        var query = MockConfig.Query() with
        {
            Environment = new Dictionary<string, string> { ["MOCK"] = new('a', length) },
        };

        if (works)
        {
            Assert.Equal(length, (await files.ReadAsync(query)).RemoteCommand!.Value.Length);
        }
        else
        {
            await Assert.ThrowsAsync<ConfigException>(() => files.ReadAsync(query));
        }
    }

    /// <summary>Windows throws an exception of its own for a path that is too long.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_length_of_a_path_is_bounded(int more, bool works)
    {
        var start = Path.GetPathRoot(MockConfig.Home) + "a";
        var folder = Path.GetDirectoryName(MockConfig.UserFile)!;
        var query = MockConfig.Query() with
        {
            Environment = new Dictionary<string, string>
            {
                ["MOCK"] = start.PadRight(ConfigTokens.LongestPath - folder.Length + more, 'a'),
            },
        };
        var files = MockConfig.With("Include ${MOCK}");

        if (works)
        {
            await files.ReadAsync(query);
            Assert.Equal(2, files.Read.Count);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConfigException>(() => files.ReadAsync(query));
            Assert.Equal((ConfigProblem.Damaged, 1), (failure.Problem, failure.Line));
        }
    }

    /// <summary>The bound holds for one reading of the files, and a "final" causes another.</summary>
    [Fact]
    public async Task Each_reading_counts_its_own_lines() =>
        await MockConfig.For(
            "x",
            [.. Enumerable.Repeat("Compression yes", ConfigReader.MostLines - 1), "Match final"]
        );

    [Fact]
    public async Task A_file_included_twice_is_noted_once()
    {
        var files = MockConfig.With("Include a a", "Match final");
        files.Texts[Beside("a")] = "MockKeyword 1\nMatch exec mock";

        var config = await files.ReadAsync(MockConfig.Query());

        Assert.Equal(
            [ConfigNoteKind.Unknown, ConfigNoteKind.MatchCommand],
            config.Notes.Select(note => note.Kind)
        );
    }

    [Fact]
    public async Task A_canceled_reading_ends()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            HostConfig.ReadAsync(MockConfig.Query(), MockConfig.With("User a"), cancel.Token)
        );
    }

    /// <summary>OpenSSH 9.6 did not finish the first line within a minute.</summary>
    [Fact]
    public async Task Patterns_made_to_be_slow_end_soon()
    {
        var slow = string.Concat(Enumerable.Repeat("*a", 30)) + "b";
        var host = new string('a', 200);

        Assert.Equal("ok", (await MockConfig.For(host, $"Host {slow} *", "User ok")).User);
    }

    [Theory]
    [InlineData("Host {0}", 5_000)]
    [InlineData("Match host {0}", 5_000)]
    [InlineData("IgnoreUnknown {0}", 5_000)]
    [InlineData("SendEnv {0}", 90)]
    public async Task Comparisons_are_bounded_for_all_lines_together(string line, int count)
    {
        var name = new string('a', 200);
        line = string.Format(CultureInfo.InvariantCulture, line, "*" + name[..100] + "b");
        // An unknown keyword is compared with the pattern of the first line.
        var lines = Enumerable.Repeat(line, count);
        if (line.StartsWith("IgnoreUnknown", StringComparison.Ordinal))
        {
            lines = [line, .. Enumerable.Repeat($"{name} 1", count)];
        }
        var query = MockConfig.Query(name) with
        {
            Environment = Enumerable.Range(0, 20).ToDictionary(i => $"{name}{i}", _ => "1"),
        };

        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            MockConfig.With([.. lines]).ReadAsync(query)
        );
        Assert.Equal(ConfigProblem.TooMuch, failure.Problem);
    }

    private static async Task CheckAsync(MockConfig files, bool works, Action<HostConfig> check)
    {
        if (works)
        {
            check(await files.ReadAsync(MockConfig.Query()));
            return;
        }
        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            files.ReadAsync(MockConfig.Query())
        );
        Assert.Equal(ConfigProblem.TooMuch, failure.Problem);
    }
}
