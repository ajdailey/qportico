using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigNamesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Each_name_of_a_host_line_comes_once_and_patterns_do_not()
    {
        var names = await ReadAsync(
            MockConfig.With(
                "User everyone",
                "Host db web",
                "HOST=\"mail\" db *.example !gate",
                "Host db? DB",
                "Match host other",
                "Host *",
                "host last # a comment"
            )
        );

        Assert.Equal(["db", "web", "mail", "DB", "last"], names.Names);
        Assert.Equal(0, names.Left);
    }

    [Fact]
    public async Task A_name_that_cannot_be_a_host_is_counted()
    {
        var names = await ReadAsync(MockConfig.With("Host a/b -x \"two words\" a\u202Eb a/b fine"));

        Assert.Equal(["fine"], names.Names);
        Assert.Equal(4, names.Left);
    }

    [Fact]
    public async Task There_is_a_bound_for_the_names()
    {
        var lines = Enumerable.Range(0, ConfigNames.Most + 3).Select(i => $"Host h{i}");

        var names = await ReadAsync(MockConfig.With([.. lines]));

        Assert.Equal(ConfigNames.Most, names.Names.Count);
        Assert.Equal(3, names.Left);
    }

    /// <summary>The includes of a block for some hosts do not count for the others.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("Host *", true)]
    [InlineData("Match ALL", true)]
    [InlineData("Host db", false)]
    [InlineData("Host * !db", false)]
    [InlineData("Match host *", false)]
    [InlineData("Match final all", false)]
    public async Task An_include_counts_where_it_is_for_every_host(string block, bool counts)
    {
        var config = MockConfig.With(block, "Include inc");
        config.Texts[Path.Combine(MockConfig.Home, ".ssh", "inc")] = "Host inside";

        var names = await ReadAsync(config);

        Assert.Equal(counts, names.Names.Contains("inside"));
    }

    /// <summary>Such a file belongs to one host or user, and a percent sign does not.</summary>
    [Fact]
    public async Task An_include_whose_path_depends_on_the_host_is_left_out()
    {
        var folder = Path.Combine(MockConfig.Home, ".ssh");
        var config = MockConfig.With("Include %h %%h ~/.ssh/%r %u");
        config.Texts[Path.Combine(folder, "%h")] = "Host percent";
        config.Texts[Path.Combine(folder, "me")] = "Host own";

        var names = await ReadAsync(config);

        Assert.Equal(["percent", "own"], names.Names);
        Assert.Equal(3, config.Read.Count);
    }

    [Theory]
    [InlineData("Host", ConfigProblem.Damaged)]
    [InlineData("\nHost \"a", ConfigProblem.Damaged)]
    [InlineData("Include", ConfigProblem.Damaged)]
    [InlineData("Include %q", ConfigProblem.Damaged)]
    [InlineData("Include config", ConfigProblem.TooMuch)]
    public async Task A_file_that_cannot_be_used_says_where(string text, ConfigProblem problem)
    {
        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            ReadAsync(MockConfig.With(text))
        );

        Assert.Equal(problem, failure.Problem);
        Assert.Equal(MockConfig.UserFile, failure.Path);
        Assert.Equal(text.Count(each => each == '\n') + 1, failure.Line);
    }

    [Fact]
    public async Task Without_a_file_there_are_no_names() =>
        Assert.Empty((await ReadAsync(new MockConfig())).Names);

    /// <summary>
    /// Each block gives a port of its own, so <c>ssh -G</c> shows another port than 22 for the hosts that have one.
    /// </summary>
    [Fact]
    public async Task The_names_are_those_that_have_a_block_for_OpenSSH()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "The ssh of Windows has other rules for paths"
        );
        Assert.SkipUnless(
            (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator)
                .Any(folder => File.Exists(Path.Combine(folder, "ssh"))),
            "ssh is not installed"
        );
        string[] hosts = ["alpha", "beta", "delta.example", "gamma"];
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 25; round++)
        {
            var port = 1000;
            foreach (var file in (string[])["one", "two", "config"])
            {
                List<string> lines = [];
                for (var line = random.Next(1, 7); line > 0; line--)
                {
                    lines.Add(
                        random.Next(5) switch
                        {
                            0 => "Host *",
                            1 => "Match all",
                            2 when file == "config" => $"Include {_folder.File("one")}",
                            3 when file == "config" => $"Include {_folder.File("t")}*",
                            _ =>
                                $"Host {hosts[random.Next(4)]} {hosts[random.Next(4)]}\nPort {++port}",
                        }
                    );
                }
                await File.WriteAllLinesAsync(
                    _folder.File(file),
                    lines,
                    TestContext.Current.CancellationToken
                );
            }
            List<string> theirs = [];
            foreach (var host in hosts)
            {
                var output = await ChildTest.OutputAsync(
                    "ssh",
                    ["-G", "-F", _folder.File("config"), "--", host]
                );
                if (!output.Split('\n').Contains("port 22"))
                {
                    theirs.Add(host);
                }
            }

            var ours = await ConfigNames.ReadAsync(
                MockConfig.Query() with
                {
                    UserFile = _folder.File("config"),
                },
                new ConfigFiles(OsTraits.Current),
                TestContext.Current.CancellationToken
            );

            Assert.True(
                theirs.SequenceEqual(ours.Names.Order(StringComparer.Ordinal)),
                $"seed {TestSettings.FuzzSeed}, round {round}: {string.Join(' ', theirs)}; "
                    + string.Join(' ', ours.Names)
            );
        }
    }

    private static Task<ConfigNames> ReadAsync(MockConfig config) =>
        ConfigNames.ReadAsync(MockConfig.Query(), config, TestContext.Current.CancellationToken);
}
