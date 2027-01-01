using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Testing;

/// <summary>
/// A small program for the tests of what QPortico starts: this assembly, started with a mark as its first argument.
/// Texts that it prints end with a null character.
/// </summary>
internal static class TestProgram
{
    private const string _mark = "--test-program";

    /// <summary>The full path of what runs.</summary>
    internal static string Path => Environment.ProcessPath!;

    /// <summary>The arguments that make it do something.</summary>
    /// <param name="what">A name in <see cref="Run"/>, with its own arguments.</param>
    internal static string[] Arguments(params string[] what)
    {
        var assembly = typeof(TestProgram).Assembly.Location;
        string[] start =
            System.IO.Path.GetFileNameWithoutExtension(Path) == "dotnet" ? [assembly] : [];
        return [.. start, _mark, .. what];
    }

    /// <summary>
    /// Makes an argument of a text that <c>exit</c> or <c>relay</c> writes as an error. It does not hold the text
    /// itself, because QPortico masks arguments in the errors.
    /// </summary>
    internal static string Hidden(string text) => Convert.ToHexString(Encoding.UTF8.GetBytes(text));

    /// <summary>The environment it needs: its runtime, and a folder for what the runtime writes.</summary>
    /// <param name="folder">A folder of the test.</param>
    /// <param name="more">What the test adds.</param>
    internal static Dictionary<string, string> Variables(
        string folder,
        params (string Name, string Value)[] more
    )
    {
        string[] kept = ["DOTNET_ROOT", "PATH", "SystemRoot"];
        return kept.Select(name => (Name: name, Value: Environment.GetEnvironmentVariable(name)))
            .Where(each => each.Value is not null)
            .Select(each => (each.Name, Value: each.Value!))
            .Append(("DOTNET_EnableDiagnostics", "0"))
            .Concat(ChildTest.Temporary(folder))
            .Concat(more)
            .ToDictionary(each => each.Item1, each => each.Item2);
    }

#pragma warning disable CA2255 // The runner's own entry point cannot be changed.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        var all = Environment.GetCommandLineArgs();
        var at = Array.IndexOf(all, _mark);
        if (at is 1 or 2)
        {
            Environment.Exit(Run(all[(at + 1)..]));
        }
    }

    /// <summary>
    /// Runs on one thread alone: until it returns, every other thread waits at the first method of this assembly.
    /// </summary>
    private static int Run(string[] arguments)
    {
        using var output = Console.OpenStandardOutput();
        switch (arguments[0])
        {
            case "arguments":
                Print(output, arguments[1..]);
                return 0;
            case "environment":
                Print(
                    output,
                    Environment
                        .GetEnvironmentVariables()
                        .Cast<System.Collections.DictionaryEntry>()
                        .Select(each => $"{each.Key}={each.Value}")
                );
                return 0;
            case "folder":
                Print(output, [Environment.CurrentDirectory]);
                return 0;
            case "exit":
                WriteHidden(arguments);
                return int.Parse(arguments[1], CultureInfo.InvariantCulture);
            case "errors":
                WriteErrors(int.Parse(arguments[1], CultureInfo.InvariantCulture));
                return 4;
            case "relay":
                return Relay(output, arguments);
            case "deaf":
                Announce(output, arguments);
                Thread.Sleep(Timeout.Infinite);
                return 0;
            case "stubborn":
                using (
                    PosixSignalRegistration.Create(PosixSignal.SIGHUP, each => each.Cancel = true)
                )
                {
                    Announce(output, arguments);
                    Thread.Sleep(Timeout.Infinite);
                }
                return 0;
            case "crash":
                Crash(arguments[1], arguments[2]);
                return 0;
            case "end":
                Console.Error.Write(arguments[2]);
                OsTraits.Current.EndAfterError(
                    new string('m', int.Parse(arguments[1], CultureInfo.InvariantCulture))
                );
                return 0;
            case "parent":
                StartChild(arguments[1..]);
                return 5;
            case "stubborn-parent":
                StartChild(["stubborn", .. arguments[1..]]);
                Thread.Sleep(Timeout.Infinite);
                return 0;
            default:
                return 99;
        }
    }

    /// <summary>Tells its number once it is ready, on the output or among the errors, when it is asked to.</summary>
    private static void Announce(Stream output, string[] arguments)
    {
        switch (arguments.ElementAtOrDefault(1))
        {
            case "output":
                Print(output, [$"{Environment.ProcessId}"]);
                break;
            case "errors":
                Console.Error.WriteLine(Environment.ProcessId);
                break;
        }
    }

    /// <summary>Copies between its own pipes and a port of this computer, and ends when the port closes.</summary>
    private static int Relay(Stream output, string[] arguments)
    {
        WriteHidden(arguments);
        using var input = Console.OpenStandardInput();
        using var socket = new TcpClient();
        socket.Connect(IPAddress.Loopback, int.Parse(arguments[1], CultureInfo.InvariantCulture));
        using var host = socket.GetStream();
        // The other thread runs no method of this assembly.
        ThreadPool.QueueUserWorkItem<Stream>(input.CopyTo, host, preferLocal: false);
        host.CopyTo(output);
        return 0;
    }

    /// <summary>Starts a program that lives on with the same pipes.</summary>
    private static void StartChild(string[] start)
    {
        var leaves = start[0] == "setsid";
        using var child = Process.Start(
            leaves
                ? new ProcessStartInfo("setsid", [Path, .. Arguments(start[1..])])
                : new ProcessStartInfo(Path, Arguments(start))
        )!;
        // Until it has left, the end of this program ends it too.
        while (leaves && Session(child.Id) != child.Id)
        {
            Thread.Sleep(5);
        }
    }

    /// <summary>Returns the number of the session of a program; Linux only.</summary>
    private static int Session(int program)
    {
        var state = File.ReadAllText($"/proc/{program}/stat");
        return int.Parse(
            state[(state.LastIndexOf(')') + 2)..].Split(' ')[3],
            CultureInfo.InvariantCulture
        );
    }

    /// <summary>
    /// Ends on an error with a text of <see cref="Hidden"/>. On Linux and macOS the end is an exit: with the real one,
    /// some systems write a report of their own outside the folder of the test.
    /// </summary>
    private static void Crash(string text, string folder)
    {
        var quoted = Encoding.UTF8.GetString(Convert.FromHexString(text));
        new UnhandledErrors("QPortico 1", OsTraits.Current)
        {
            Folder = folder,
            End = OperatingSystem.IsWindows()
                ? null
                : error =>
                {
                    Console.Error.Write(error);
                    Environment.Exit(6);
                },
        }.Register();
        throw new InvalidOperationException(quoted, new IOException($"No /x/{quoted}_key"));
    }

    /// <summary>Writes the text of <see cref="Hidden"/> as an error, when there is one.</summary>
    private static void WriteHidden(string[] arguments) =>
        Console.Error.Write(
            Encoding.UTF8.GetString(Convert.FromHexString(arguments.ElementAtOrDefault(2) ?? ""))
        );

    private static void WriteErrors(int lines)
    {
        for (var line = 0; line < lines; line++)
        {
            Console.Error.WriteLine($"mock error {line}");
        }
    }

    private static void Print(Stream output, IEnumerable<string> texts)
    {
        output.Write(Encoding.UTF8.GetBytes(string.Concat(texts.Select(text => text + '\0'))));
        output.Flush();
    }
}
