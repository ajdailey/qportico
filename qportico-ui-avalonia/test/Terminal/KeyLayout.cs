using Avalonia.Input;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>
/// The writing keys of a layout of Windows, and their events as the toolkit reports them there. It stands in for the
/// layout of the system.
/// </summary>
internal sealed class KeyLayout : IKeyboardLayout
{
    /// <summary>The places of the keys, row by row, as the rows of a layout have them.</summary>
    private static readonly PhysicalKey[] _places =
    [
        PhysicalKey.Backquote,
        .. Enumerable.Range(0, 9).Select(each => PhysicalKey.Digit1 + each),
        PhysicalKey.Digit0,
        PhysicalKey.Minus,
        PhysicalKey.Equal,
        .. Letters("QWERTYUIOP"),
        PhysicalKey.BracketLeft,
        PhysicalKey.BracketRight,
        PhysicalKey.Backslash,
        .. Letters("ASDFGHJKL"),
        PhysicalKey.Semicolon,
        PhysicalKey.Quote,
        .. Letters("ZXCVBNM"),
        PhysicalKey.Comma,
        PhysicalKey.Period,
        PhysicalKey.Slash,
    ];

    internal static readonly KeyLayout Us = new(
        "`1234567890-=" + "qwertyuiop[]\\" + "asdfghjkl;'" + "zxcvbnm,./",
        "~!@#$%^&*()_+" + "QWERTYUIOP{}|" + "ASDFGHJKL:\"" + "ZXCVBNM<>?"
    );

    internal static readonly KeyLayout German = new(
        "^1234567890ß´" + "qwertzuiopü+#" + "asdfghjklöä" + "yxcvbnm,.-",
        "°!\"§$%&/()=?`" + "QWERTZUIOPÜ*'" + "ASDFGHJKLÖÄ" + "YXCVBNM;:_"
    );

    internal static readonly KeyLayout French = new(
        "²&é\"'(-è_çà)=" + "azertyuiop^$*" + "qsdfghjklmù" + "wxcvbn,;:!",
        "²1234567890°+" + "AZERTYUIOP¨£µ" + "QSDFGHJKLM%" + "WXCVBN?./§"
    );

    /// <summary>The French layout for typists: signs and letters with an accent in the places of US letters.</summary>
    internal static readonly KeyLayout Bepo = new(
        "$\"«»()@+-/*=%" + "bépoè^vdljzwç" + "auie,ctsrnm" + "àyx.k'qghf",
        "#1234567890°`" + "BÉPOÈ!VDLJZWÇ" + "AUIE;CTSRNM" + "ÀYX:K?QGHF"
    );

    internal static readonly KeyLayout Russian = new(
        "ё1234567890-=" + "йцукенгшщзхъ\\" + "фывапролджэ" + "ячсмитьбю.",
        "Ё!\"№;%:?*()_+" + "ЙЦУКЕНГШЩЗХЪ/" + "ФЫВАПРОЛДЖЭ" + "ЯЧСМИТЬБЮ,"
    );

    private readonly Dictionary<PhysicalKey, (char Plain, char Shifted)> _keys;

    private KeyLayout(string plain, string shifted) =>
        _keys = _places
            .Zip(plain.Zip(shifted))
            .ToDictionary(each => each.First, each => each.Second);

    internal IEnumerable<PhysicalKey> Places => _keys.Keys;

    public KeySigns? Find(KeyEventArgs e) =>
        _keys.TryGetValue(e.PhysicalKey, out var key)
            ? new KeySigns($"{key.Plain}", $"{key.Shifted}")
            : null;

    internal string Types(PhysicalKey place, bool shift) =>
        $"{(shift ? _keys[place].Shifted : _keys[place].Plain)}";

    /// <summary>
    /// The event of Windows: no symbol with Ctrl, and with Alt alone that of the key without Shift, a letter as a capital.
    /// </summary>
    internal KeyEventArgs Event(PhysicalKey place, KeyModifiers held)
    {
        var plain = _keys[place].Plain;
        // A key that types an ASCII letter has its name. Another script has the names of the US keys.
        var isLetter = char.IsAsciiLetter(plain);
        var us = place.ToQwertyKey();
        return new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key =
                isLetter ? Key.A + (char.ToLowerInvariant(plain) - 'a')
                : plain == ',' ? Key.OemComma
                : plain >= '\u0400' && us is >= Key.A and <= Key.Z ? us
                : Key.Oem8,
            PhysicalKey = place,
            KeySymbol = held.HasFlag(KeyModifiers.Alt) ? $"{char.ToUpperInvariant(plain)}" : null,
            KeyText = (held & ~KeyModifiers.Shift) == 0 ? Types(place, held != 0) : null,
            AlternateKeyText = Types(place, held.HasFlag(KeyModifiers.Shift)),
            KeyModifiers = held,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.Win32),
        };
    }

    private static IEnumerable<PhysicalKey> Letters(string names) =>
        names.Select(each => PhysicalKey.A + (each - 'A'));
}
