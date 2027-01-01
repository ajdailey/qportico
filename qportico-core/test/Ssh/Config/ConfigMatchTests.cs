using System.Net;
using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigMatchTests
{
    [Theory]
    [InlineData("x", "x", true)]
    [InlineData("*", "x", true)]
    [InlineData("a x", "x", true)]
    [InlineData("a,x", "x", false)]
    [InlineData("* !x", "x", false)]
    [InlineData("!x *", "x", false)]
    [InlineData("!a", "x", false)]
    [InlineData("X", "x", false)]
    [InlineData("X", "X", true)]
    [InlineData("10.0.0.?", "10.0.0.7", true)]
    [InlineData("10.0.0.?", "10.0.0.77", false)]
    [InlineData("x # y", "x", true)]
    [InlineData("a # x", "x", false)]
    public Task Host(string patterns, string host, bool expected) =>
        Check($"Host {patterns}", MockConfig.Query(host), expected);

    [Theory]
    [InlineData("all", true)]
    [InlineData("host x", true)]
    [InlineData("host x all", true)]
    [InlineData("host y all", false)]
    [InlineData("host=x", true)]
    [InlineData("HOST X", true)]
    [InlineData("host a,x", true)]
    [InlineData("host *,!x", false)]
    [InlineData("!host x", false)]
    [InlineData("originalhost X", true)]
    [InlineData("user me", true)]
    [InlineData("user ME", false)]
    [InlineData("localuser me host x", true)]
    [InlineData("localuser me host y", false)]
    [InlineData("tagged \"\"", true)]
    [InlineData("originalhost \"\"", false)]
    [InlineData("tagged a", false)]
    [InlineData("sessiontype shell", true)]
    [InlineData("sessiontype exec", false)]
    [InlineData("command \"\"", true)]
    [InlineData("command top", false)]
    [InlineData("canonical", false)]
    [InlineData("!canonical", true)]
    [InlineData("canonical all", false)]
    [InlineData("canonical final", true)]
    [InlineData("!canonical final", false)]
    [InlineData("final", true)]
    [InlineData("!final", true)]
    [InlineData("final all", true)]
    [InlineData("final host y", false)]
    [InlineData("localnetwork 192.0.2.0/24", true)]
    [InlineData("localnetwork 198.51.100.0/24,192.0.2.0/24", true)]
    [InlineData("localnetwork 198.51.100.0/24", false)]
    [InlineData("exec \"mock-command\"", false)]
    [InlineData("!exec \"mock-command\"", false)]
    [InlineData("version *", false)]
    [InlineData("!version *", false)]
    public Task Match(string conditions, bool expected) =>
        Check(
            $"Match {conditions}",
            MockConfig.Query() with
            {
                Addresses = () => [IPAddress.IPv6Loopback, IPAddress.Parse("192.0.2.9")],
            },
            expected
        );

    /// <summary>Two conditions keep the first names, whatever lines above them say.</summary>
    [Theory]
    [InlineData("originalhost x", true)]
    [InlineData("originalhost real", false)]
    [InlineData("host real", true)]
    [InlineData("localuser me", true)]
    [InlineData("localuser other", false)]
    [InlineData("user other", true)]
    public async Task Conditions_see_the_lines_above(string conditions, bool expected)
    {
        var config = await MockConfig.For(
            "x",
            "Hostname real",
            "User other",
            $"Match {conditions}",
            "Port 7"
        );

        Assert.Equal(expected ? 7 : null, config.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("host")]
    [InlineData("mock x")]
    [InlineData("all host x")]
    [InlineData("!all")]
    [InlineData("all=x")]
    [InlineData("localnetwork 192.0.2.0")]
    [InlineData("localnetwork a/8")]
    public async Task A_condition_that_is_not_understood_ends_the_attempt(string conditions)
    {
        var failure = await MockConfig.FailAsync("Host other", $"Match {conditions}");

        Assert.Equal((ConfigProblem.Damaged, 2), (failure.Problem, failure.Line));
    }

    [Fact]
    public async Task Conditions_see_what_stands_above_them()
    {
        var config = await MockConfig.For(
            "x",
            "Match user late",
            "Port 1",
            "Match all",
            "Hostname REAL",
            "Tag blue",
            "User late",
            "Match host real user late tagged b*",
            "Port 2"
        );

        Assert.Equal(("real", 2), (config.Host, config.Port));
    }

    /// <summary>In the second reading <c>Host</c> sees the real name, and nothing counts twice.</summary>
    [Fact]
    public async Task A_final_block_makes_a_second_reading()
    {
        string[] lines =
        [
            "Hostname real",
            "LocalForward 1 h:1",
            "Ciphers mock",
            "Host real",
            "User late",
        ];
        Assert.Null((await MockConfig.For("x", lines)).User);

        var config = await MockConfig.For("x", [.. lines, "Match final", "Port 5"]);

        Assert.Equal(("late", 5), (config.User, config.Port));
        Assert.Single(config.Forwards);
        Assert.Single(config.Notes);
    }

    [Fact]
    public async Task A_final_block_does_not_change_the_host() =>
        Assert.Equal("x", (await MockConfig.For("x", "Match final", "Hostname real")).Host);

    /// <summary>OpenSSH has the name in lower case by then.</summary>
    [Fact]
    public async Task In_the_second_reading_the_name_is_in_lower_case()
    {
        string[] lines = ["Host alpha", "User late", "Match host ALPHA"];

        Assert.Null((await MockConfig.For("Alpha", lines)).User);
        Assert.Equal("late", (await MockConfig.For("Alpha", [.. lines, "Match final"])).User);
    }

    [Fact]
    public async Task Not_final_counts_in_the_first_reading_and_makes_no_second()
    {
        var config = await MockConfig.For(
            "x",
            "Hostname real",
            "Host real",
            "User late",
            "Match !final",
            "Port 5"
        );

        Assert.Equal((null, 5), (config.User, config.Port));
    }

    private static async Task Check(string line, ConfigQuery query, bool expected)
    {
        var config = await MockConfig.With(line, "Port 9").ReadAsync(query);

        Assert.Equal(expected ? 9 : null, config.Port);
    }
}
