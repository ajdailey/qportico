using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QPortico.App.Cli;
using QPortico.App.I18n;
using QPortico.Core.Logging;

namespace QPortico.App.Tests.Cli;

public sealed class CommandLineTests
{
    private readonly SecretNames _names = new();

    [Fact]
    public void No_arguments_open_the_window() =>
        Assert.Equal(new CommandLine(CommandAction.OpenWindow), CommandLine.Parse([], _names));

    [Theory]
    [InlineData("-h", CommandAction.ShowHelp)]
    [InlineData("--help", CommandAction.ShowHelp)]
    [InlineData("-v", CommandAction.ShowVersion)]
    [InlineData("--version", CommandAction.ShowVersion)]
    public void Information_options_choose_the_action(string option, CommandAction action) =>
        Assert.Equal(action, CommandLine.Parse([option], _names).Action);

    [Fact]
    public void Settings_takes_a_folder_with_spaces()
    {
        var parsed = CommandLine.Parse(["--settings", "my folder"], _names);

        Assert.Equal(new CommandLine(CommandAction.OpenWindow, "my folder"), parsed);
    }

    [Theory]
    [InlineData("error", LogLevel.Error)]
    [InlineData("warn", LogLevel.Warning)]
    [InlineData("info", LogLevel.Information)]
    [InlineData("1", LogLevel.Information)]
    [InlineData("2", LogLevel.Debug)]
    [InlineData("trace", LogLevel.Trace)]
    public void Debug_sets_the_level(string value, LogLevel level) =>
        Assert.Equal(level, CommandLine.Parse(["-d", value], _names).Level);

    [Fact]
    public void Log_writes_the_debug_log_file() =>
        Assert.True(CommandLine.Parse(["--log"], _names).DebugLogFile);

    [Fact]
    public void A_destination_opens_a_session()
    {
        var parsed = CommandLine.Parse(["--log", "me@river:2222"], _names);

        Assert.Equal(CommandAction.OpenWindow, parsed.Action);
        Assert.Equal("me@river:2222", parsed.Host);
        Assert.StartsWith(
            "Unexpected argument: b\n",
            CommandLine.Parse(["a", "b"], _names).Error,
            StringComparison.Ordinal
        );
    }

    /// <summary>The message goes to a terminal, which would act on them.</summary>
    [Fact]
    public void An_error_shows_no_control_characters_of_the_argument() =>
        Assert.StartsWith(
            "Unexpected argument: b_[31m_\n",
            CommandLine.Parse(["a", "b\e[31m\u202e"], _names).Error,
            StringComparison.Ordinal
        );

    [Fact]
    public void An_unknown_level_is_an_error_that_names_the_levels()
    {
        var error = CommandLine.Parse(["-d", "loud"], _names).Error;

        Assert.StartsWith(
            "Unknown log level: loud\nUse error, warn, info, debug or trace, or 1 (info), 2 (debug) or 3 (trace).\n",
            error,
            StringComparison.Ordinal
        );
        string[] levels = ["error", "warn", "info", "debug", "trace", "1", "2", "3"];
        Assert.All(levels, level => Assert.Null(CommandLine.Parse(["-d", level], _names).Error));
    }

    [Fact]
    public void The_help_names_the_default_level()
    {
        var name = Regex
            .Match(
                Messages.Get(UiText.CliUsage),
                @"The default is (\w+)",
                RegexOptions.NonBacktracking
            )
            .Groups[1]
            .Value;

        var named = CommandLine.Parse(["-d", name], _names);
        Assert.Null(named.Error);
        Assert.Equal(CommandLine.Parse([], _names).Level, named.Level);
    }

    [Theory]
    [InlineData("--debug")]
    [InlineData("--settings")]
    [InlineData("--settings", "")]
    [InlineData("--unknown")]
    [InlineData("-host")]
    [InlineData("--debug", "loud")]
    public void An_error_names_the_argument_and_the_help(params string[] arguments)
    {
        var parsed = CommandLine.Parse(arguments, _names);

        Assert.Equal(CommandAction.Fail, parsed.Action);
        Assert.Contains(
            arguments[^1] is "loud" ? "loud" : arguments[0],
            parsed.Error,
            StringComparison.Ordinal
        );
        Assert.EndsWith("qportico --help", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_that_is_no_host_is_an_error_that_names_it()
    {
        var parsed = CommandLine.Parse(["two\u0001words"], _names);

        Assert.Equal(CommandAction.Fail, parsed.Action);
        Assert.StartsWith("Not a saved host", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_error_for_an_unknown_name_hides_what_can_be_a_password() =>
        Assert.StartsWith(
            "Not a saved host and not a host to connect to: ...",
            CommandLine.BadHost("me:flagword@two words", _names).Error,
            StringComparison.Ordinal
        );

    /// <summary>Only the list of hosts tells whether there is one.</summary>
    [Fact]
    public void A_text_that_can_be_the_name_of_a_saved_host_is_passed_on()
    {
        Assert.Equal("two words", CommandLine.Parse(["two words"], _names).Host);
        Assert.Equal("Database, main", CommandLine.Parse(["--log", "Database, main"], _names).Host);
    }
}
