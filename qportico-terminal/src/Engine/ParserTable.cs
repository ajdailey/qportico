namespace QPortico.Terminal.Engine;

/// <summary>
/// What the bytes before the current one were. The states named <c>End</c> follow an ESC inside
/// the string. The states from <see cref="SystemCommand"/> on are inside a string.
/// </summary>
internal enum ParserState : byte
{
    Ground,
    Escape,
    EscapeIntermediate,
    EscapeIgnore,
    ControlEntry,
    ControlParameter,
    ControlIntermediate,
    ControlIgnore,
    SystemCommand,
    SystemCommandEnd,
    DeviceEntry,
    DeviceParameter,
    DeviceIntermediate,
    SettingQuery,
    SettingQueryEnd,
    PictureData,
    PictureDataEnd,
    IgnoredString,
    IgnoredStringEnd,
}

/// <summary>What the parser does with a byte.</summary>
internal enum ParserAction : byte
{
    None,
    Print,
    Decode,
    Execute,
    Substitute,
    Begin,
    Collect,
    Parameter,
    DispatchEscape,
    DispatchControl,
    BeginString,
    Put,
    Mark,
    EndSystemCommandByBell,
    EndSystemCommand,
    EndSettingQuery,
    BeginPicture,
    PutPicture,
    EndPicture,

    /// <summary>Drops the picture. The byte is not read and acts again in the next state.</summary>
    CancelPicture,
}

/// <summary>
/// The transitions of the DEC VT500 state machine (https://vt100.net/emu/dec_ansi_parser), with
/// these changes: a colon separates subparameters; ESC inside a string waits for the byte that
/// tells ST from a new sequence; only <c>DCS $ q</c> and pictures, <c>DCS q</c>, are told from other
/// DCS; a byte from 0x80 up belongs to a character, so it cancels a sequence and never acts as a
/// control or a final byte. CAN outside a sequence is a control like others, because it is part of a
/// ZMODEM header.
/// </summary>
internal static class ParserTable
{
    private const int StateBits = 8;
    private const byte Bell = 0x07;
    private const byte Cancel = 0x18;
    private const byte Substitute = 0x1A;
    private const byte Escape = 0x1B;
    private const byte Delete = 0x7F;

    private static readonly ushort[] _entries = Build();

    /// <summary>Returns the action for a byte and the state after it.</summary>
    /// <param name="state">The state before the byte.</param>
    /// <param name="value">The byte.</param>
    internal static (ParserAction Action, ParserState Next) Step(ParserState state, byte value)
    {
        var entry = _entries[(int)state << 8 | value];
        return ((ParserAction)(entry >> StateBits), (ParserState)(byte)entry);
    }

    private static ushort[] Build()
    {
        var entries = new ushort[Enum.GetValues<ParserState>().Length << 8];
        foreach (var state in Enum.GetValues<ParserState>())
        {
            var row = entries.AsSpan((int)state << 8, 1 << 8);
            var afterEscape = Fill(row, state);
            if (state != ParserState.Ground)
            {
                Set(row, Cancel, Cancel, ParserAction.None, ParserState.Ground);
            }
            Set(row, Substitute, Substitute, ParserAction.Substitute, ParserState.Ground);
            Set(row, Escape, Escape, ParserAction.Begin, afterEscape);
            SetCancel(row, state);
        }
        return entries;
    }

    /// <summary>
    /// What cancels a picture acts as after a plain ESC. CAN and SUB have the same effect there as in a
    /// string.
    /// </summary>
    private static void SetCancel(Span<ushort> row, ParserState state)
    {
        if (state == ParserState.PictureData)
        {
            Set(row, Cancel, Cancel, ParserAction.CancelPicture, ParserState.Escape);
            Set(row, Substitute, Substitute, ParserAction.CancelPicture, ParserState.Escape);
        }
        else if (state == ParserState.PictureDataEnd)
        {
            Set(row, 0x00, 0xFF, ParserAction.CancelPicture, ParserState.Escape);
            Set(row, '\\', '\\', ParserAction.EndPicture, ParserState.Ground);
        }
    }

    /// <summary>Fills the row of a state, without CAN, SUB and ESC.</summary>
    /// <returns>The state after ESC.</returns>
    private static ParserState Fill(Span<ushort> row, ParserState state)
    {
        switch (state)
        {
            case ParserState.Ground:
                SetSequence(row, state);
                Set(row, ' ', '~', ParserAction.Print, state);
                Set(row, Cancel, Cancel, ParserAction.Execute, state);
                return ParserState.Escape;
            case ParserState.Escape:
                SetEscape(row);
                return ParserState.Escape;
            case ParserState.EscapeIntermediate:
                SetSequence(row, state);
                Set(row, ' ', '/', ParserAction.Collect, state);
                Set(row, '0', '~', ParserAction.DispatchEscape, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.EscapeIgnore:
                SetSequence(row, state);
                Set(row, ' ', '/', ParserAction.None, state);
                Set(row, '0', '~', ParserAction.None, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.ControlEntry:
                SetParameters(row, state);
                Set(row, '<', '?', ParserAction.Collect, ParserState.ControlParameter);
                return ParserState.Escape;
            case ParserState.ControlParameter:
                SetParameters(row, state);
                Set(row, '<', '?', ParserAction.None, ParserState.ControlIgnore);
                return ParserState.Escape;
            case ParserState.ControlIntermediate:
                SetSequence(row, state);
                Set(row, ' ', '/', ParserAction.Collect, state);
                Set(row, '0', '?', ParserAction.None, ParserState.ControlIgnore);
                Set(row, '@', '~', ParserAction.DispatchControl, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.ControlIgnore:
                SetSequence(row, state);
                Set(row, ' ', '?', ParserAction.None, state);
                Set(row, '@', '~', ParserAction.None, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.SystemCommand:
                SetString(row, state, ParserAction.Put, state);
                Set(row, 0x00, 0x1F, ParserAction.Mark, state);
                Set(row, Delete, Delete, ParserAction.Mark, state);
                Set(row, Bell, Bell, ParserAction.EndSystemCommandByBell, ParserState.Ground);
                return ParserState.SystemCommandEnd;
            case ParserState.SystemCommandEnd:
                SetEscape(row);
                Set(row, '\\', '\\', ParserAction.EndSystemCommand, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.DeviceEntry:
                SetString(row, state, ParserAction.None, ParserState.IgnoredString);
                Set(row, '$', '$', ParserAction.None, ParserState.DeviceIntermediate);
                SetPictureStart(row);
                return ParserState.IgnoredStringEnd;
            case ParserState.DeviceParameter:
                SetString(row, state, ParserAction.None, ParserState.IgnoredString);
                SetPictureStart(row);
                return ParserState.IgnoredStringEnd;
            case ParserState.DeviceIntermediate:
                SetString(row, state, ParserAction.None, ParserState.IgnoredString);
                Set(row, 'q', 'q', ParserAction.None, ParserState.SettingQuery);
                return ParserState.IgnoredStringEnd;
            case ParserState.SettingQuery:
                SetString(row, state, ParserAction.Put, state);
                return ParserState.SettingQueryEnd;
            case ParserState.SettingQueryEnd:
                SetEscape(row);
                Set(row, '\\', '\\', ParserAction.EndSettingQuery, ParserState.Ground);
                return ParserState.Escape;
            case ParserState.PictureData:
                Set(row, 0x00, 0xFF, ParserAction.PutPicture, state);
                Set(row, Bell, Bell, ParserAction.EndPicture, ParserState.Ground);
                return ParserState.PictureDataEnd;
            case ParserState.PictureDataEnd:
                return ParserState.Escape;
            case ParserState.IgnoredString:
                SetString(row, state, ParserAction.None, state);
                return ParserState.IgnoredStringEnd;
            case ParserState.IgnoredStringEnd:
                SetEscape(row);
                Set(row, '\\', '\\', ParserAction.None, ParserState.Ground);
                return ParserState.Escape;
            default:
                throw new ArgumentOutOfRangeException(nameof(state));
        }
    }

    /// <summary>The bytes that act the same in text and in every sequence.</summary>
    private static void SetSequence(Span<ushort> row, ParserState stay)
    {
        Set(row, 0x00, 0x1F, ParserAction.Execute, stay);
        Set(row, Delete, Delete, ParserAction.None, stay);
        Set(row, 0x80, 0xFF, ParserAction.Decode, ParserState.Ground);
    }

    /// <summary>After ESC. What followed it in a string, other than ST, has canceled the string.</summary>
    private static void SetEscape(Span<ushort> row)
    {
        SetSequence(row, ParserState.Escape);
        Set(row, ' ', '/', ParserAction.Collect, ParserState.EscapeIntermediate);
        Set(row, '0', '~', ParserAction.DispatchEscape, ParserState.Ground);
        Set(row, '[', '[', ParserAction.None, ParserState.ControlEntry);
        Set(row, ']', ']', ParserAction.BeginString, ParserState.SystemCommand);
        Set(row, 'P', 'P', ParserAction.BeginString, ParserState.DeviceEntry);
        Set(row, 'X', 'X', ParserAction.BeginString, ParserState.IgnoredString);
        Set(row, '^', '_', ParserAction.BeginString, ParserState.IgnoredString);
    }

    /// <summary>What can lead to a picture after <c>DCS</c>.</summary>
    private static void SetPictureStart(Span<ushort> row)
    {
        Set(row, '0', '9', ParserAction.Parameter, ParserState.DeviceParameter);
        Set(row, ';', ';', ParserAction.Parameter, ParserState.DeviceParameter);
        Set(row, 'q', 'q', ParserAction.BeginPicture, ParserState.PictureData);
    }

    private static void SetParameters(Span<ushort> row, ParserState state)
    {
        SetSequence(row, state);
        Set(row, ' ', '/', ParserAction.Collect, ParserState.ControlIntermediate);
        Set(row, '0', ';', ParserAction.Parameter, ParserState.ControlParameter);
        Set(row, '@', '~', ParserAction.DispatchControl, ParserState.Ground);
    }

    /// <summary>A string ignores C0 and DEL.</summary>
    private static void SetString(
        Span<ushort> row,
        ParserState state,
        ParserAction action,
        ParserState next
    )
    {
        Set(row, 0x00, 0x1F, ParserAction.None, state);
        Set(row, ' ', '~', action, next);
        Set(row, Delete, Delete, ParserAction.None, state);
        Set(row, 0x80, 0xFF, action, next);
    }

    private static void Set(
        Span<ushort> row,
        int first,
        int last,
        ParserAction action,
        ParserState next
    ) => row[first..(last + 1)].Fill((ushort)((int)action << StateBits | (int)next));
}
