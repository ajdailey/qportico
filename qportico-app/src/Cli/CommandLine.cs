using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.Core.Util;

namespace QPortico.App.Cli;

/// <summary>A parsed command line.</summary>
/// <param name="Action">What the program does.</param>
/// <param name="Settings">The <c>--settings</c> folder, or null.</param>
/// <param name="Level">The level logged to standard error.</param>
/// <param name="DebugLogFile">True to write the debug log file for this run.</param>
/// <param name="Error">The message for <see cref="CommandAction.Fail"/>, else null.</param>
/// <param name="Destination">The host to open a session on, or null.</param>
public sealed record CommandLine(
    CommandAction Action,
    string? Settings = null,
    LogLevel Level = LogLevel.Warning,
    bool DebugLogFile = false,
    string? Error = null,
    Destination? Destination = null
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
                case ['-', ..]:
                    return Fail(UiText.CliUnknownOption, argument);
                default:
                    if (parsed.Destination is not null)
                    {
                        return Fail(UiText.CliUnexpectedArgument, argument);
                    }
                    if (Destination.Parse(argument) is not { } destination)
                    {
                        return Fail(UiText.CliBadDestination, argument);
                    }
                    parsed = parsed with { Destination = destination };
                    break;
            }
        }
        return parsed;
    }

    /// <summary>Names an argument without the characters that would control the terminal.</summary>
    private static CommandLine Fail(UiText text, string argument) =>
        new(
            CommandAction.Fail,
            Error: Messages.Format(
                text,
                HostText.Clean(argument, new(HostTextLength.Name, Replacement: '_'))
            )
        );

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
