using Avalonia.Input;
using Microsoft.Extensions.Logging;
using QPortico.Core.Concurrency;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Platform;

/// <summary>The keyboard layout of the system, for every window.</summary>
internal static class KeyboardLayout
{
    private static IKeyboardLayout? _system;
    private static ILogger? _log;

    /// <summary>Chooses the class of the platform. Call it once the toolkit is ready.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="workers">Runs what follows the X server; null leaves its layout unknown.</param>
    /// <param name="log">Receives the failure of a query, after which the layout is unknown.</param>
    internal static void Start(OsTraits os, Workers? workers, ILogger log)
    {
        _log = log;
        switch (os.KeyboardSource)
        {
            case KeyboardSource.Windows:
                _system = new WindowsKeyboardLayout();
                break;
            case KeyboardSource.Mac:
                _system = new MacKeyboardLayout();
                break;
            default:
                var server = new X11KeyboardLayout();
                _system =
                    workers?.TryStart("keyboard layout", server.FollowAsync) == true
                        ? server
                        : null;
                break;
        }
    }

    /// <inheritdoc cref="IKeyboardLayout.Find"/>
    internal static KeySigns? Find(KeyEventArgs e)
    {
        try
        {
            return _system?.Find(e);
        }
        catch (Exception failure)
            when (failure is DllNotFoundException or EntryPointNotFoundException)
        {
            _system = null;
            _log?.LogWarning(FailureText.Quiet(failure), "The keyboard layout is not known");
            return null;
        }
    }
}
