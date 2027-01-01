using Avalonia.Input;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Passes keys and text to the session. The toolkit reports neither repeats nor lost releases, so this holds the
/// keys that are down.
/// </summary>
/// <remarks>
/// A program sees a release only for a key whose press it could see: no shortcut, no key of a menu, no key that an
/// input method took.
/// </remarks>
/// <param name="input">Receives the keys.</param>
/// <param name="keys">Translates them.</param>
/// <param name="mac">True where the system reports no release while Cmd is held.</param>
internal sealed class KeyInput(ISessionInput input, KeyMapper keys, bool mac)
{
    private readonly Dictionary<Id, TerminalKeyPress> _held = [];
    private (Id Id, TerminalKeyPress Press)? _typing;

    /// <summary>Takes a key that went down or repeats, other than a modifier key.</summary>
    /// <param name="e">The event.</param>
    /// <returns>True when the key does not type. One that does arrives in <see cref="Type"/> too.</returns>
    internal bool Down(KeyEventArgs e)
    {
        _typing = null;
        if (KeyNames.Modifier(e) is not null)
        {
            return false;
        }
        var id = Id.Of(e);
        var action = _held.ContainsKey(id) ? TerminalKeyAction.Repeat : TerminalKeyAction.Press;
        if (keys.Press(e) is { } press)
        {
            Send(id, press with { Action = action });
            return true;
        }
        if (id != default && keys.Typed(e) is { } typed)
        {
            _typing = (id, typed with { Action = action });
        }
        return false;
    }

    /// <summary>
    /// Takes typed text. It belongs to the key before it only when that key alone types it, which a dead key and
    /// an input method change.
    /// </summary>
    /// <param name="text">The text.</param>
    internal void Type(string text)
    {
        var typing = _typing;
        _typing = null;
        if (typing is { } key && key.Press.Text == text)
        {
            Send(key.Id, key.Press);
        }
        else
        {
            input.Type(text);
        }
    }

    /// <summary>
    /// Takes a modifier or lock key that went down. The window handles Alt itself, so it also comes from a handled
    /// event.
    /// </summary>
    /// <param name="e">The event.</param>
    internal void ModifierDown(KeyEventArgs e)
    {
        var id = Id.Of(e);
        if (KeyNames.Modifier(e) is { } key && !_held.ContainsKey(id))
        {
            Send(id, new TerminalKeyPress(key, KeyState.Held(e) | Own(key)));
        }
    }

    /// <summary>Takes a key that went up.</summary>
    /// <param name="e">The event.</param>
    internal void Up(KeyEventArgs e)
    {
        _typing = null;
        if (_held.Remove(Id.Of(e), out var press))
        {
            var own = Own(press.Key);
            var held = KeyState.Held(e) & ~Chosen(press) & ~own;
            // The key on the other side can still be down.
            held |= _held.Values.Any(other => Own(other.Key) == own) ? own : 0;
            Release(press, held);
        }
        if (mac && KeyNames.Modifier(e) is TerminalKey.LeftSuper or TerminalKey.RightSuper)
        {
            foreach (var (id, other) in _held.Where(key => Own(key.Value.Key) == 0).ToList())
            {
                _held.Remove(id);
                Release(other, KeyState.Held(e) & ~TerminalModifiers.Super);
            }
        }
    }

    /// <summary>Releases every key, because their events go elsewhere from now on.</summary>
    internal void ReleaseAll()
    {
        _typing = null;
        foreach (var press in _held.Values)
        {
            Release(press, TerminalModifiers.None);
        }
        _held.Clear();
    }

    private void Send(Id id, TerminalKeyPress press)
    {
        if (id != default)
        {
            _held[id] = press;
        }
        input.Press(press);
    }

    private void Release(TerminalKeyPress press, TerminalModifiers held) =>
        input.Press(
            press with
            {
                Action = TerminalKeyAction.Release,
                Modifiers = held,
                Text = null,
            }
        );

    /// <summary>Returns the modifiers that can have chosen the character of a key that typed.</summary>
    private static TerminalModifiers Chosen(TerminalKeyPress press) =>
        press.Text is null ? 0 : TerminalModifiers.Control | TerminalModifiers.Alt;

    /// <summary>Returns the modifier a key stands for; none for a lock.</summary>
    private static TerminalModifiers Own(TerminalKey key) =>
        key switch
        {
            TerminalKey.LeftShift or TerminalKey.RightShift => TerminalModifiers.Shift,
            TerminalKey.LeftControl or TerminalKey.RightControl => TerminalModifiers.Control,
            TerminalKey.LeftAlt or TerminalKey.RightAlt => TerminalModifiers.Alt,
            TerminalKey.LeftSuper or TerminalKey.RightSuper => TerminalModifiers.Super,
            _ => 0,
        };

    /// <summary>A key by its place, or by its name where the place is not known.</summary>
    private readonly record struct Id(PhysicalKey Place, Key Key)
    {
        internal static Id Of(KeyEventArgs e) =>
            e.PhysicalKey == PhysicalKey.None ? new(default, e.Key) : new(e.PhysicalKey, default);
    }
}
