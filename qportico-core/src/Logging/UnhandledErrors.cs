using System.Text;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Logging;

/// <summary>
/// Writes the error that ends the program to a crash file, without the names of <see cref="SecretNames"/>. .NET then
/// prints the error to standard error, and on Windows into the event log, as it is. So when it has such a name, the
/// program ends before that, with the masked text.
/// </summary>
public sealed class UnhandledErrors
{
    /// <summary>The number of exceptions described when their own texts cannot be masked.</summary>
    private const int _most = 100;

    private readonly string _heading;
    private readonly OsTraits _os;
    private readonly Func<string, string> _hide;

    /// <summary>Creates the handler; <see cref="Register"/> starts it.</summary>
    /// <param name="heading">The first line of a crash file, such as the program's version.</param>
    /// <param name="os">Creates the file for the user's account only.</param>
    /// <param name="names">The names to hide.</param>
    public UnhandledErrors(string heading, OsTraits os, SecretNames names)
        : this(heading, os, names.Apply) { }

    internal UnhandledErrors(string heading, OsTraits os, Func<string, string> hide) =>
        (_heading, _os, _hide) = (heading, os, hide);

    /// <summary>The log folder; null, the default, writes no file.</summary>
    public string? Folder { get; set; }

    /// <summary>Ends the program with a text on standard error. A test gives its own.</summary>
    public Action<string> End { private get; init; } = Environment.FailFast;

    /// <summary>Handles each error that nobody catches, until the process ends.</summary>
    public void Register() =>
        AppDomain.CurrentDomain.UnhandledException += (_, crash) => Handle(crash.ExceptionObject);

    /// <summary>Writes the file, and ends the program when .NET must not print the error.</summary>
    internal void Handle(object error)
    {
        var (text, isWhole) = Describe(error);
        if (Folder is { } folder)
        {
            CrashLog.Write(folder, _os, _heading, text);
        }
        if (!isWhole)
        {
            End(CrashLog.Clean(text));
        }
    }

    /// <summary>Returns the text to write, and whether it is the error's own one.</summary>
    private (string Text, bool IsWhole) Describe(object error)
    {
        try
        {
            var whole = $"{error}";
            var text = _hide(LogHub.Cut(whole, CrashLog.LongestError));
            return (text, text == whole);
        }
        catch (Exception)
        {
            // The mask or the error itself has failed, for example without memory.
            return (WithoutTexts(error), false);
        }
    }

    /// <summary>Gives the kinds of an error and of those behind it, and where they came from: no name is there.</summary>
    private static string WithoutTexts(object error)
    {
        var text = new StringBuilder("The texts of the errors are left out.");
        var next = new Stack<object>([error]);
        for (var i = 0; i < _most && next.TryPop(out var each); i++)
        {
            text.AppendLine().Append(each.GetType());
            if (each is not Exception exception)
            {
                continue;
            }
            if (Origin(exception) is { Length: > 0 } origin)
            {
                text.AppendLine().Append(origin);
            }
            if (exception is AggregateException { InnerExceptions: var all })
            {
                foreach (var one in all.Reverse())
                {
                    next.Push(one);
                }
            }
            else if (exception.InnerException is { } inner)
            {
                next.Push(inner);
            }
        }
        return text.ToString();
    }

    private static string? Origin(Exception exception)
    {
        try
        {
            return exception.StackTrace;
        }
        catch (Exception)
        {
            // A type can have its own, which fails.
            return null;
        }
    }
}
