using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The modes a program sets, saves and asks for by number. The screen holds those that change what
/// printing does. The two resets cover the modes of this class, not those of the screen.
/// </summary>
/// <param name="screen">Holds the modes 4, ?6, ?7, ?69 and which screen shows.</param>
/// <param name="eraser">Clears the alternate screen.</param>
internal sealed class ModeSet(Screen screen, Eraser eraser)
{
    private const Mode Initial = Mode.CursorVisible | Mode.AlternateScroll;

    /// <summary>What a soft reset puts into the initial state.</summary>
    private const Mode Soft =
        Mode.ApplicationCursor
        | Mode.ApplicationKeypad
        | Mode.CursorBlinks
        | Mode.CursorVisible
        | Mode.Updating
        | Mode.SchemeReports;

    private const int NotKnown = 0;
    private const int IsOn = 1;
    private const int IsOff = 2;
    private const int AlwaysOn = 3;
    private const int AlwaysOff = 4;

    /// <summary>One value per mode that has one, so it does not grow.</summary>
    private readonly Dictionary<int, int> _saved = [];
    private Mode _on = Initial;

    /// <summary>The shape of the cursor.</summary>
    internal CursorShape Shape { get; private set; }

    /// <summary>The mouse events the program asked for.</summary>
    internal MouseTracking Mouse { get; private set; }

    /// <summary>The forms of keys the program asked for.</summary>
    internal ExtendedKeys Keys { get; } = new();

    /// <summary>
    /// The user's setting, which no output changes. Without pictures their modes are reported as unknown.
    /// </summary>
    internal bool ShowsPictures { get; set; } = true;

    /// <summary>One mode.</summary>
    /// <param name="mode">The mode.</param>
    internal bool this[Mode mode]
    {
        get => (_on & mode) != 0;
        set => _on = value ? _on | mode : _on & ~mode;
    }

    /// <summary>
    /// Puts all modes, the forms of keys and the cursor's shape into the initial state. Saved modes stay.
    /// </summary>
    internal void Reset()
    {
        Keys.Reset();
        _on = Initial;
        Shape = CursorShape.Block;
        Mouse = MouseTracking.None;
    }

    /// <summary>
    /// The part of a soft reset this class holds. Reverse, the mouse, focus, paste and new line
    /// stay.
    /// </summary>
    internal void SoftReset()
    {
        Keys.Reset();
        _on = _on & ~Soft | Initial & Soft;
        Shape = CursorShape.Block;
    }

    /// <summary>Sets the cursor's shape and blinking, as DECSCUSR numbers them.</summary>
    /// <param name="style">0 to 6; others change nothing.</param>
    internal void SetCursor(int style)
    {
        if (style <= 6)
        {
            Shape = style switch
            {
                <= 2 => CursorShape.Block,
                <= 4 => CursorShape.Underline,
                _ => CursorShape.Bar,
            };
            this[Mode.CursorBlinks] = style == 0 || style % 2 == 1;
        }
    }

    /// <summary>Sets a mode without a marker.</summary>
    /// <param name="number">The number; one without a function changes nothing.</param>
    /// <param name="on">True for <c>h</c>.</param>
    internal void SetPlain(int number, bool on)
    {
        switch (number)
        {
            case 4:
                screen.Insert = on;
                break;
            case 20:
                this[Mode.NewLine] = on;
                break;
        }
    }

    /// <summary>Sets a mode with the marker <c>?</c>.</summary>
    /// <param name="number">The number; one without a function changes nothing.</param>
    /// <param name="on">True for <c>h</c>.</param>
    internal void Set(int number, bool on)
    {
        switch (number)
        {
            case 6:
                screen.SetOrigin(on);
                break;
            case 7:
                screen.Wrap = on;
                break;
            case 9 or 1000 or 1002 or 1003:
                Mouse = on ? (MouseTracking)number : MouseTracking.None;
                break;
            case 47:
                Show(on);
                break;
            case 69:
                screen.SetSideMargins(on);
                break;
            case 1047:
                SetAlternate(on);
                break;
            case 1048 when on:
                screen.Save();
                break;
            case 1048:
                screen.Restore();
                break;
            case 1049:
                SetAlternateWithCursor(on);
                break;
            case 2004:
                this[Mode.BracketedPaste] = on;
                if (on)
                {
                    // A shell does it at each prompt, which is no part of a link left open.
                    screen.EndLink();
                }
                break;
            default:
                this[ModeOf(number)] = on;
                break;
        }
    }

    /// <summary>Saves the value of a mode with the marker <c>?</c>, one per mode.</summary>
    /// <param name="number">The number.</param>
    internal void Save(int number)
    {
        if (number == 1048)
        {
            screen.Save();
        }
        else if (ValueOf(number) is { } value)
        {
            _saved[number] = value;
        }
    }

    /// <summary>
    /// Sets a mode as it was saved; it can be done again. A mode never saved keeps its value. The
    /// screen is changed without clearing it or restoring the cursor.
    /// </summary>
    /// <param name="number">The number.</param>
    internal void Restore(int number)
    {
        if (number == 1048)
        {
            screen.Restore();
        }
        else if (_saved.TryGetValue(number, out var value))
        {
            switch (number)
            {
                case 9 or 1000 or 1002 or 1003:
                    Mouse = (MouseTracking)value;
                    break;
                case 47 or 1047 or 1049:
                    Show(value != 0);
                    break;
                default:
                    Set(number, value != 0);
                    break;
            }
        }
    }

    /// <summary>Gives what DECRQM reports for a mode without a marker.</summary>
    /// <param name="number">The number.</param>
    internal int ReportPlain(int number) =>
        number switch
        {
            4 => screen.Insert ? IsOn : IsOff,
            20 => this[Mode.NewLine] ? IsOn : IsOff,
            _ => NotKnown,
        };

    /// <summary>Gives what DECRQM reports for a mode with the marker <c>?</c>.</summary>
    /// <param name="number">The number.</param>
    internal int Report(int number) =>
        number switch
        {
            80 or 1070 or 8452 when !ShowsPictures => NotKnown,
            // Pictures never share color registers.
            1070 => AlwaysOn,
            // Columns by a program's choice, and an eighth bit for Alt.
            3 or 1034 => AlwaysOff,
            9 or 1000 or 1002 or 1003 => (int)Mouse == number ? IsOn : IsOff,
            1048 => IsOn,
            _ => ValueOf(number) switch
            {
                null => NotKnown,
                0 => IsOff,
                _ => IsOn,
            },
        };

    /// <summary>Gives a value to save, or null for a mode without a function.</summary>
    private int? ValueOf(int number)
    {
        switch (number)
        {
            case 6:
                return screen.Origin ? 1 : 0;
            case 7:
                return screen.Wrap ? 1 : 0;
            case 9 or 1000 or 1002 or 1003:
                return (int)Mouse;
            case 47 or 1047 or 1049:
                return screen.IsAlternate ? 1 : 0;
            case 69:
                return screen.HasSideMargins ? 1 : 0;
            default:
                var mode = ModeOf(number);
                return mode == Mode.None ? null
                    : this[mode] ? 1
                    : 0;
        }
    }

    private static Mode ModeOf(int number) =>
        number switch
        {
            1 => Mode.ApplicationCursor,
            5 => Mode.Reverse,
            12 => Mode.CursorBlinks,
            25 => Mode.CursorVisible,
            66 => Mode.ApplicationKeypad,
            80 => Mode.PictureAtTop,
            1004 => Mode.Focus,
            1006 => Mode.SgrMouse,
            1007 => Mode.AlternateScroll,
            2004 => Mode.BracketedPaste,
            2026 => Mode.Updating,
            2031 => Mode.SchemeReports,
            8452 => Mode.CursorAfterPicture,
            _ => Mode.None,
        };

    private void Show(bool alternate)
    {
        screen.Show(alternate);
        Keys.Show(alternate);
    }

    /// <summary>Mode ?1047: clears the alternate screen when it is left.</summary>
    private void SetAlternate(bool on)
    {
        if (!on && screen.IsAlternate)
        {
            eraser.Clear();
        }
        Show(on);
    }

    /// <summary>
    /// Mode ?1049: saves the cursor in the slot of the screen that shows and clears the alternate one,
    /// also when it shows already. The way back restores that of the main screen, also from there.
    /// </summary>
    private void SetAlternateWithCursor(bool on)
    {
        if (on)
        {
            screen.Save();
            Show(true);
            eraser.Clear();
        }
        else
        {
            Show(false);
            screen.Restore();
        }
    }
}
