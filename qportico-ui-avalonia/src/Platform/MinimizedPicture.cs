using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Platform;

/// <summary>What the system shows as the preview of a window in place of its content.</summary>
internal interface IMinimizedPicture
{
    /// <summary>True where the previews never show the content.</summary>
    bool IsAlways { get; }

    /// <summary>Prepares a window for the picture, for as long as it lives.</summary>
    /// <param name="window">The window.</param>
    /// <param name="isOn">True to show the picture at once.</param>
    /// <param name="minimizes">Called before the window is minimized, where the system tells.</param>
    /// <exception cref="InvalidOperationException">The system did not take it.</exception>
    void Set(Window window, bool isOn, Action minimizes);

    /// <summary>Changes what the previews of a window show.</summary>
    /// <param name="window">The window.</param>
    /// <param name="isOn">True for the picture, false for the content.</param>
    /// <exception cref="InvalidOperationException">The system did not take it.</exception>
    void Switch(Window window, bool isOn);

    /// <summary>Completes once the system has the present content of a window and no earlier one.</summary>
    /// <param name="window">The window, which is not minimized.</param>
    Task DrawAsync(Window window);
}

/// <summary>
/// Keeps the content of windows out of the previews of the taskbar and of the Dock. A minimized window draws
/// nothing, so the system would go on to show its last picture for hours.
/// <para>
/// A window shows the picture while <see cref="IsOn"/> is set, and while it shows a password. Every shown password
/// is hidden once its window is minimized. That alone is not enough on Windows: Show Desktop (Win+D) minimizes a
/// window without the message that comes before, and leaves one with an open dialog as it is.
/// </para>
/// </summary>
internal static class MinimizedPicture
{
    private static readonly Dictionary<Window, Preview> _windows = [];

    private static IMinimizedPicture? _picture;
    private static ILogger? _log;

    /// <summary>
    /// Whether the previews of every window show the picture, where that is a choice. A change counts for open
    /// windows too.
    /// </summary>
    internal static bool IsOn
    {
        get;
        set
        {
            field = value;
            foreach (var window in _windows.Keys)
            {
                Apply(window);
            }
        }
    }

    static MinimizedPicture()
    {
        // It comes before the window shows for the first time, for each kind of window.
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Open(window));
        Window.WindowClosedEvent.AddClassHandler<Window>((window, _) => _windows.Remove(window));
        ShownSecrets.Changed += Follow;
        Window.WindowStateProperty.Changed.AddClassHandler<Window>(
            (window, change) =>
            {
                if (change.GetNewValue<WindowState>() == WindowState.Minimized)
                {
                    ShownSecrets.Hide(window);
                }
                FollowAll();
            }
        );
        WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>((_, _) => FollowAll());
    }

    /// <summary>Returns the class for a platform, or null where the system has nothing of the kind.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="icon">Opens the icon of the program, a PNG, in one of <see cref="PlainPicture.Sides"/>.</param>
    /// <param name="log">Receives failures.</param>
    internal static IMinimizedPicture? Create(OsTraits os, Func<int, Stream> icon, ILogger log) =>
        os.WindowPreview switch
        {
            WindowPreview.Taskbar => new WindowsMinimizedPicture(icon, log),
            WindowPreview.Dock => new MacMinimizedPicture(icon),
            _ => null,
        };

    /// <summary>Gives the picture to every window that opens from now on.</summary>
    /// <param name="picture">The class, or null.</param>
    /// <param name="log">Receives the first failure.</param>
    internal static void Use(IMinimizedPicture? picture, ILogger log) =>
        (_picture, _log) = (picture, log);

    /// <summary>Prepares a window, or tries again once it is open. The second failure goes to the log.</summary>
    private static void Open(Window window)
    {
        if (_picture is not { } picture)
        {
            return;
        }
        if (Try(Prepare) is not null)
        {
            window.Opened += (_, _) => Report(Try(Prepare));
        }

        void Prepare()
        {
            var preview = new Preview { HasShown = ShownSecrets.Has(window) };
            preview.IsOn = Wants(preview);
            picture.Set(window, preview.IsOn, () => ShownSecrets.Hide(window));
            _windows[window] = preview;
        }
    }

    /// <summary>
    /// Follows the shown passwords of a window. The picture comes before the characters are drawn, as the toolkit
    /// draws later than it tells. It goes once the system has the window without them.
    /// </summary>
    private static void Follow(Window window)
    {
        if (!_windows.TryGetValue(window, out var preview))
        {
            return;
        }
        // An earlier wait does not count any more.
        preview.Turn++;
        if (ShownSecrets.Has(window))
        {
            preview.HasShown = true;
            Apply(window);
        }
        else if (preview.HasShown && CanShow(window))
        {
            _ = ReleaseAsync(window, preview);
        }
    }

    private static void FollowAll()
    {
        foreach (var window in _windows.Keys.ToList())
        {
            Follow(window);
        }
    }

    /// <summary>Lets the previews show the content again. The task does not fail.</summary>
    private static async Task ReleaseAsync(Window window, Preview preview)
    {
        var turn = preview.Turn;
        try
        {
            await _picture!.DrawAsync(window);
            if (turn == preview.Turn && _windows.ContainsKey(window) && CanShow(window))
            {
                preview.HasShown = false;
                Apply(window);
            }
        }
        catch (Exception e)
        {
            // The picture stays.
            Report(e);
        }
    }

    /// <summary>
    /// Whether the window is on the screen and draws. While the desktop is shown, no window of the program is
    /// active, and the system can keep an earlier picture.
    /// </summary>
    private static bool CanShow(Window window)
    {
        return window.WindowState != WindowState.Minimized && IsActive(window);

        static bool IsActive(Window each) => each.IsActive || each.OwnedWindows.Any(IsActive);
    }

    private static bool Wants(Preview preview) =>
        IsOn || preview.HasShown || _picture is { IsAlways: true };

    private static void Apply(Window window)
    {
        var preview = _windows[window];
        var isOn = Wants(preview);
        if (isOn != preview.IsOn && _picture is { } picture)
        {
            var failure = Try(() => picture.Switch(window, isOn));
            if (failure is null)
            {
                preview.IsOn = isOn;
            }
            Report(failure);
        }
    }

    private static void Report(Exception? failure)
    {
        if (failure is not null)
        {
            _log?.LogWarning(
                FailureText.Quiet(failure),
                "The system can show the last content of a minimized window"
            );
            _log = null;
        }
    }

    private static Exception? Try(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception e)
        {
            // Passwords are hidden when the window is minimized, so the program can go on.
            return e;
        }
    }

    /// <summary>What the previews of a window show.</summary>
    private sealed class Preview
    {
        /// <summary>True for the picture.</summary>
        internal bool IsOn { get; set; }

        /// <summary>True from a shown password until the system has the window without it.</summary>
        internal bool HasShown { get; set; }

        /// <summary>Counts the changes, so that a wait for an earlier state ends without effect.</summary>
        internal int Turn { get; set; }
    }
}
