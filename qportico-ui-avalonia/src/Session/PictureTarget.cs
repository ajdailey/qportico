using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using QPortico.App.Command;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Ui.Platform;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Session;

/// <summary>
/// The picture the commands for pictures mean. An open menu holds the one of the moment it opened, so the host
/// cannot put another in its place.
/// </summary>
/// <param name="terminal">Returns the terminal, or null before there is one.</param>
/// <param name="changed">Called when <see cref="Picture"/> can have changed.</param>
internal sealed class PictureTarget(Func<TerminalControl?> terminal, Action changed)
{
    private bool _isHeld;
    private TerminalPicture? _held;
    private Point? _pointer;

    /// <summary>The picture, or null.</summary>
    internal TerminalPicture? Picture => _isHeld ? _held : PictureChoice.Lowest(terminal()?.Frame);

    /// <summary>Follows the context menu of the terminal.</summary>
    /// <param name="host">The control that has the menu.</param>
    /// <param name="menu">The menu.</param>
    internal void Follow(Control host, ContextMenu menu)
    {
        // Before the menu opens, which it does in the bubbling part of the same event.
        host.AddHandler(
            Control.ContextRequestedEvent,
            (_, e) =>
                _pointer =
                    terminal() is { } shown && e.TryGetPosition(shown, out var place)
                        ? place
                        : null,
            RoutingStrategies.Tunnel
        );
        menu.Opening += (_, _) =>
        {
            if (_pointer is { } place)
            {
                Hold(terminal()?.PictureAt(place));
            }
            else
            {
                Hold();
            }
            _pointer = null;
            foreach (var item in menu.Items.OfType<CommandMenuItem>())
            {
                if (item.Id is CommandId.CopyPicture or CommandId.SavePicture)
                {
                    item.IsEnabled = _held is not null;
                }
            }
        };
        menu.Closed += (_, _) => Release();
    }

    /// <summary>Holds the picture that counts when nobody pointed at one.</summary>
    internal void Hold() => Hold(PictureChoice.Lowest(terminal()?.Frame));

    /// <summary>Follows the frames again.</summary>
    internal void Release()
    {
        (_isHeld, _held) = (false, null);
        changed();
    }

    private void Hold(TerminalPicture? picture)
    {
        (_isHeld, _held) = (true, picture);
        changed();
    }
}
