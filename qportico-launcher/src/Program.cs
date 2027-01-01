using QPortico.App.About;
using QPortico.App.Cli;
using QPortico.App.I18n;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Launcher;

/// <summary>The entry point of the program.</summary>
internal static class Program
{
    /// <summary>Exit status of a command line the program does not accept.</summary>
    internal const int UsageError = 2;

    [STAThread]
    private static int Main(string[] arguments)
    {
        var names = new SecretNames();
        var errors = new UnhandledErrors(
            $"{AppInfo.Name} {AppInfo.Version}, {OsTraits.Description}, {OsTraits.Runtime}",
            OsTraits.Current,
            names
        );
        errors.Register();
        return Run(arguments, names, Console.Out, Console.Error, commandLine =>
            Gui.Run(commandLine, names, errors)
        );
    }

    /// <summary>Runs a command line.</summary>
    /// <param name="arguments">The arguments, without the program name.</param>
    /// <param name="names">Learns the users of the hosts.</param>
    /// <param name="output">Receives the help and version text.</param>
    /// <param name="error">Receives an error message.</param>
    /// <param name="openWindow">Runs the user interface and returns the exit status.</param>
    /// <returns>The exit status.</returns>
    internal static int Run(
        IReadOnlyList<string> arguments,
        SecretNames names,
        TextWriter output,
        TextWriter error,
        Func<CommandLine, int> openWindow
    )
    {
        var commandLine = CommandLine.Parse(arguments, names);
        switch (commandLine.Action)
        {
            case CommandAction.ShowHelp:
                output.WriteLine(Messages.Get(UiText.CliUsage));
                return 0;
            case CommandAction.ShowVersion:
                output.WriteLine($"{AppInfo.Name} {AppInfo.Version}");
                return 0;
            case CommandAction.Fail:
                error.WriteLine(commandLine.Error);
                return UsageError;
            default:
                return openWindow(commandLine);
        }
    }
}
