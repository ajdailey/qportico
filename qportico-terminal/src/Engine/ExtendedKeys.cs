using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The forms of keys a program asked for beyond the usual ones, so that it can tell
/// <c>Shift+Enter</c> from <c>Enter</c>: the flags of the kitty keyboard protocol, whose forms
/// <see cref="KittyKeyEncoder"/> has, and <c>modifyOtherKeys</c> of xterm in <see cref="ExtendedKeyEncoder"/>.
/// </summary>
internal sealed class ExtendedKeys
{
    /// <summary>No two keys send the same.</summary>
    internal const int Disambiguate = 1;

    /// <summary>Repeats and releases are told apart from presses.</summary>
    internal const int EventTypes = 2;

    /// <summary>A key also names its character with Shift and that of its place on a US keyboard.</summary>
    internal const int AlternateKeys = 4;

    /// <summary>Text, Enter, Tab, Backspace and the modifier keys have codes too.</summary>
    internal const int AllKeys = 8;

    /// <summary>With <see cref="AllKeys"/>, a key also carries the text it types.</summary>
    internal const int AssociatedText = 16;

    /// <summary>The most flags one screen saves. A further one replaces the oldest.</summary>
    internal const int MostSaved = 8;

    private const int AllFlags =
        Disambiguate | EventTypes | AlternateKeys | AllKeys | AssociatedText;
    private const int HighestLevel = 2;

    private readonly Flags _main = new();
    private readonly Flags _alternate = new();
    private Flags _shown;
    private int _levelBefore;

    /// <summary>Creates the state in which every key has its usual form.</summary>
    internal ExtendedKeys() => _shown = _main;

    /// <summary>The flags of the screen that shows, 0 to 31.</summary>
    internal int Current => _shown.Current;

    /// <summary>The level of <c>modifyOtherKeys</c>, 0 to 2.</summary>
    internal int OtherKeys { get; private set; }

    /// <summary>Sets the level of <c>modifyOtherKeys</c>.</summary>
    /// <param name="level">The level; one over 2 changes nothing.</param>
    internal void SetOtherKeys(int level)
    {
        if (level <= HighestLevel)
        {
            OtherKeys = level;
        }
    }

    /// <summary>Encodes a key in the form asked for. Flags count before <c>modifyOtherKeys</c>.</summary>
    /// <param name="press">The key.</param>
    /// <returns>What it sends, empty for nothing, or null when <see cref="KeyEncoder"/> has its form.</returns>
    internal string? Encode(TerminalKeyPress press) =>
        Current != 0 ? KittyKeyEncoder.Encode(press, Current)
        // What xterm has no form for.
        : press.Text is not null
        || press.Action == TerminalKeyAction.Release
        || press.Modifiers.HasFlag(TerminalModifiers.Super)
            ? null
        : ExtendedKeyEncoder.Encode(
            press with
            {
                Modifiers = press.Modifiers & KeyEncoder.Usual,
            },
            OtherKeys
        );

    /// <summary>Changes the flags of the screen that shows.</summary>
    /// <param name="flags">The flags.</param>
    /// <param name="change">1 to replace, 2 to add, 3 to remove; others change nothing.</param>
    internal void Set(int flags, int change) =>
        _shown.Current = change switch
        {
            1 => flags & AllFlags,
            2 => _shown.Current | flags & AllFlags,
            3 => _shown.Current & ~flags,
            _ => _shown.Current,
        };

    /// <summary>Saves the flags of the screen that shows, then sets new ones.</summary>
    /// <param name="flags">The new flags.</param>
    internal void Push(int flags) => _shown.Push(flags & AllFlags);

    /// <summary>Returns to flags saved before.</summary>
    /// <param name="count">How many times; beyond those saved, no flag is left.</param>
    internal void Pop(int count) => _shown.Pop(count);

    /// <summary>
    /// Follows the screen that shows. Leaving the alternate one ends what a program turned on there, also
    /// one that ended without turning it off.
    /// </summary>
    /// <param name="alternate">True for the alternate screen.</param>
    internal void Show(bool alternate)
    {
        if (alternate == (_shown == _alternate))
        {
            return;
        }
        if (alternate)
        {
            _levelBefore = OtherKeys;
            _shown = _alternate;
        }
        else
        {
            // Off stays off: a program can turn it on before it enters the screen and off before it leaves.
            OtherKeys = OtherKeys == 0 ? 0 : _levelBefore;
            _alternate.Clear();
            _shown = _main;
        }
    }

    /// <summary>Gives every key its usual form on both screens and forgets what was saved.</summary>
    internal void Reset()
    {
        (OtherKeys, _levelBefore) = (0, 0);
        _main.Clear();
        _alternate.Clear();
    }

    /// <summary>The flags of one screen.</summary>
    private sealed class Flags
    {
        private readonly List<int> _saved = [];

        internal int Current { get; set; }

        internal void Push(int flags)
        {
            if (_saved.Count == MostSaved)
            {
                _saved.RemoveAt(0);
            }
            _saved.Add(Current);
            Current = flags;
        }

        internal void Pop(int count)
        {
            if (count > _saved.Count)
            {
                Clear();
                return;
            }
            var place = _saved.Count - count;
            Current = _saved[place];
            _saved.RemoveRange(place, count);
        }

        internal void Clear()
        {
            Current = 0;
            _saved.Clear();
        }
    }
}
