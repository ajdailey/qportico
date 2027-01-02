namespace QPortico.App.Command;

/// <summary>
/// The keys of the shortcuts. A key that types is named by the character it types, whatever its
/// place on the keyboard.
/// </summary>
public enum StrokeKey
{
    /// <summary>The letter A.</summary>
    A,

    /// <summary>The letter B.</summary>
    B,

    /// <summary>The letter C.</summary>
    C,

    /// <summary>The letter J.</summary>
    J,

    /// <summary>The letter N.</summary>
    N,

    /// <summary>The letter O.</summary>
    O,

    /// <summary>The letter Q.</summary>
    Q,

    /// <summary>The letter V.</summary>
    V,

    /// <summary>The letter W.</summary>
    W,

    /// <summary>The key that types a comma without Shift, also when Shift is held.</summary>
    Comma,

    /// <summary>The character <c>=</c>.</summary>
    Equal,

    /// <summary>The character <c>+</c>.</summary>
    Plus,

    /// <summary>The character <c>-</c>.</summary>
    Minus,

    /// <summary>The digit 0.</summary>
    Zero,

    /// <summary>Plus on the keypad.</summary>
    KeypadPlus,

    /// <summary>Minus on the keypad.</summary>
    KeypadMinus,

    /// <summary>Page Down.</summary>
    PageDown,

    /// <summary>Page Up.</summary>
    PageUp,
}

/// <summary>A key pressed with Cmd on macOS and with Ctrl elsewhere.</summary>
/// <param name="Key">The key.</param>
/// <param name="Shift">True with Shift; of the signs only the comma has it, as the others count as typed.</param>
public readonly record struct KeyStroke(StrokeKey Key, bool Shift = false)
{
    /// <summary>Names the keys, for example <c>Ctrl+Shift+C</c>.</summary>
    /// <param name="mac">True for macOS names.</param>
    public string Text(bool mac)
    {
        var key = Key switch
        {
            StrokeKey.Comma => ",",
            StrokeKey.Equal => "=",
            StrokeKey.Plus => "+",
            StrokeKey.Minus => "-",
            StrokeKey.Zero => "0",
            StrokeKey.KeypadPlus => "Keypad +",
            StrokeKey.KeypadMinus => "Keypad -",
            StrokeKey.PageDown => "PgDn",
            StrokeKey.PageUp => "PgUp",
            _ => Key.ToString(),
        };
        return (mac ? "Cmd+" : "Ctrl+") + (Shift ? "Shift+" : "") + key;
    }
}

/// <summary>A key stroke and the command it runs.</summary>
/// <param name="Command">The command.</param>
/// <param name="Stroke">The keys.</param>
public sealed record Binding(CommandId Command, KeyStroke Stroke);
