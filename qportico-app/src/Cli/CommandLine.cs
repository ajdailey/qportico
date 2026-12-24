using Microsoft.Extensions.Logging;
using QPortico.App.I18n;

namespace QPortico.App.Cli;

/// <summary>A parsed command line.</summary>
/// <param name="Action">What the program does.</param>
/// <param name="Settings">The <c>--settings</c> folder, or null.</param>
/// <param name="Level">The level logged to standard error.</param>
/// <param name="DebugLogFile">True to write the debug log file for this run.</param>
/// <param name="Error">The message for <see cref="CommandAction.Fail"/>, else null.</param>
public sealed record CommandLine(
    CommandAction Action,
    string? Settings = null,
    LogLevel Level = LogLevel.Warning,
    bool DebugLogFile = false,
    string? Error = null
)
{
    /// <summary>
    /// Parses the arguments. The first error, <c>--help</c> or <c>--version</c> decides the action.
    /// </summary>
    /// <param name="arguments">The arguments, without the program name.</param>
    public static CommandLine Parse(IReadOnlyList<string> arguments)
    {
        var parsed = new CommandLine(CommandAction.OpenWindow);
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            switch (argument)
            {
                case "-h" or "--help":
                    return parsed with { Action = CommandAction.ShowHelp };
                case "-v" or "--version":
                    return parsed with { Action = CommandAction.ShowVersion };
                case "-l" or "--log":
                    parsed = parsed with { DebugLogFile = true };
                    break;
                case "-d" or "--debug" or "--settings":
                    if (i + 1 == arguments.Count || arguments[i + 1].Length == 0)
                    {
                        return Fail(UiText.CliMissingValue, argument);
                    }
                    var value = arguments[++i];
                    if (argument == "--settings")
                    {
                        parsed = parsed with { Settings = value };
                    }
                    else if (ParseLevel(value) is { } level)
                    {
                        parsed = parsed with { Level = level };
                    }
                    else
                    {
                        return Fail(UiText.CliBadLevel, value);
                    }
                    break;
                default:
                    return Fail(
                        argument.StartsWith('-')
                            ? UiText.CliUnknownOption
                            : UiText.CliUnexpectedArgument,
                        argument
                    );
            }
        }
        return parsed;
    }

    private static CommandLine Fail(UiText text, string argument) =>
        new(CommandAction.Fail, Error: Messages.Format(text, argument));

    private static LogLevel? ParseLevel(string value) =>
        value switch
        {
            "error" => LogLevel.Error,
            "warn" => LogLevel.Warning,
            "info" or "1" => LogLevel.Information,
            "debug" or "2" => LogLevel.Debug,
            "trace" or "3" => LogLevel.Trace,
            _ => null,
        };
}
