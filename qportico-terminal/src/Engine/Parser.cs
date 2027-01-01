using System.Buffers;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Splits a program's output into text, controls, sequences and strings. The output is untrusted:
/// the parser accepts any bytes and its memory does not grow. What the handler receives does not
/// depend on where the output is cut between two calls, except where a run of text ends.
/// </summary>
/// <param name="handler">Receives the parts.</param>
internal sealed class Parser(IParserHandler handler)
{
    /// <summary>
    /// The longest run of text in one call, so that a handler can pause within a long line.
    /// </summary>
    internal const int LongestRun = 1024;

    /// <summary>
    /// The longest part of a picture in one call. It is shorter, because these bytes can already take
    /// 4 MB.
    /// </summary>
    internal const int LongestPicturePart = 128;

    /// <summary>
    /// The longest control sequence that acts, from ESC to the final byte, without the C0 controls
    /// and DEL inside it.
    /// </summary>
    internal const int LongestSequence = 1024;

    /// <summary>The longest string that acts, without C0 controls and DEL.</summary>
    internal const int LongestString = 8192;

    private const int SymbolForSubstitute = 0x2426;
    private const int FirstAfterC1 = 0xA0;

    private static readonly SearchValues<byte> _notInString = SearchValues.Create([
        .. Enumerable.Range(0, 0x20).Select(value => (byte)value),
        0x7F,
    ]);

    private static readonly SearchValues<byte> _endsPicture = SearchValues.Create([
        0x07,
        0x18,
        0x1A,
        0x1B,
    ]);

    private readonly Utf8Decoder _utf8 = new();
    private readonly ParameterBuffer _parameters = new();
    private readonly byte[] _string = new byte[LongestString];
    private int _stringLength;
    private bool _stringTooLong;
    private bool _stringHadControls;
    private long _swallowed;
    private int _sequenceLength;
    private char _marker;
    private char _first;
    private char _second;
    private bool _writing;
    private bool _failed;

    /// <summary>The state after the last byte.</summary>
    internal ParserState State { get; private set; }

    /// <summary>
    /// True inside an OSC, DCS, APC, PM or SOS string, which hides all output until it ends. The
    /// parser never ends one by itself.
    /// </summary>
    internal bool InString => State >= ParserState.SystemCommand;

    /// <summary>
    /// The bytes read since the string began, without its introducer; 0 outside a string. Read it
    /// between writes.
    /// </summary>
    internal long SwallowedBytes => InString ? _swallowed : 0;

    /// <summary>
    /// The sum of the bytes each step could look at. A step that could look at all the rest would
    /// make the time grow with the square of the output, and this count shows it.
    /// </summary>
    internal long OfferedBytes { get; private set; }

    /// <summary>Parses output until its end or until the handler pauses.</summary>
    /// <param name="output">The bytes, as received.</param>
    /// <returns>
    /// The bytes read, at least one of any output. The caller passes the rest again.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The handler called the parser, or threw in an earlier write.
    /// </exception>
    internal int Write(ReadOnlySpan<byte> output)
    {
        if (_writing)
        {
            throw new InvalidOperationException("A handler must not call the parser");
        }
        if (_failed)
        {
            throw new InvalidOperationException("The handler threw in an earlier write");
        }
        _writing = _failed = true;
        try
        {
            var read = Read(output);
            _swallowed += read;
            _failed = false;
            return read;
        }
        finally
        {
            _writing = false;
        }
    }

    /// <summary>
    /// Ends the string that hides the output, as CAN does. Output that comes later shows.
    /// </summary>
    internal void EndString()
    {
        if (InString)
        {
            if (State is ParserState.PictureData or ParserState.PictureDataEnd)
            {
                handler.EndPicture(false);
            }
            State = ParserState.Ground;
        }
    }

    private int Read(ReadOnlySpan<byte> output)
    {
        var at = 0;
        while (at < output.Length)
        {
            // Only text holds the start of a character, so the state is Ground.
            if (_utf8.Holds)
            {
                var read = Decode(Window(output, at));
                if (read == 0 && at == 0)
                {
                    // On a pause, reads the byte that ended the character and nothing after it.
                    output = handler.Paused ? output[..1] : output;
                    continue;
                }
                at += read;
            }
            else
            {
                var value = output[at];
                (var action, State) = ParserTable.Step(State, value);
                switch (action)
                {
                    case ParserAction.Print:
                        at += Print(Window(output, at));
                        break;
                    case ParserAction.Decode:
                        at += Decode(Window(output, at));
                        break;
                    case ParserAction.Parameter:
                        at += Parameters(Window(output, at));
                        continue;
                    case ParserAction.Put:
                        at += Put(Window(output, at));
                        continue;
                    case ParserAction.PutPicture:
                        at += PutPicture(Window(output, at));
                        break;
                    case ParserAction.CancelPicture:
                        handler.EndPicture(false);
                        continue;
                    case ParserAction.BeginString:
                        at++;
                        BeginString(at);
                        continue;
                    default:
                        at++;
                        if (!Act(action, value))
                        {
                            continue;
                        }
                        break;
                }
            }
            if (handler.Paused)
            {
                break;
            }
        }
        return at;
    }

    /// <summary>What a step may look at. Its length is limited, as the step may read one byte.</summary>
    private ReadOnlySpan<byte> Window(ReadOnlySpan<byte> output, int at)
    {
        var window = output.Slice(at, Math.Min(output.Length - at, LongestRun));
        OfferedBytes += window.Length;
        return window;
    }

    /// <summary>Does what a single byte asks for.</summary>
    /// <returns>True when the handler was called.</returns>
    private bool Act(ParserAction action, byte value)
    {
        switch (action)
        {
            case ParserAction.Execute:
                handler.Execute(value);
                return true;
            case ParserAction.Substitute:
                handler.Print(SymbolForSubstitute);
                return true;
            case ParserAction.Begin:
                Begin();
                return false;
            case ParserAction.Collect:
                Collect((char)value);
                return false;
            case ParserAction.DispatchEscape:
                handler.Escape(Name(value));
                return true;
            case ParserAction.DispatchControl:
                return DispatchControl(Name(value));
            case ParserAction.Mark:
                _stringHadControls = true;
                return false;
            case ParserAction.EndSystemCommandByBell:
            case ParserAction.EndSystemCommand:
                if (_stringTooLong)
                {
                    handler.LongSystemCommand(SystemCommand.ReadNumberOfCut(_string));
                    return true;
                }
                handler.SystemCommand(
                    new SystemCommand(
                        _string.AsSpan(0, _stringLength),
                        action == ParserAction.EndSystemCommandByBell,
                        _stringHadControls
                    )
                );
                return true;
            case ParserAction.EndSettingQuery:
                if (_stringTooLong)
                {
                    return false;
                }
                handler.SettingQuery(_string.AsSpan(0, _stringLength));
                return true;
            case ParserAction.BeginPicture:
                handler.BeginPicture(_parameters.View);
                return true;
            case ParserAction.EndPicture:
                handler.EndPicture(true);
                return true;
            default:
                return false;
        }
    }

    private int Print(ReadOnlySpan<byte> output)
    {
        var end = output.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E);
        var run = end < 0 ? output : output[..end];
        handler.Print(run);
        return run.Length;
    }

    private int Decode(ReadOnlySpan<byte> output)
    {
        var read = _utf8.Decode(output, out var scalar);
        // An encoded C1 control has no effect.
        if (scalar >= FirstAfterC1)
        {
            handler.Print(scalar);
        }
        return read;
    }

    /// <summary>
    /// Reads digits and separators, which leave the state as it is. In a DCS a colon is none: it
    /// makes the string an ignored one.
    /// </summary>
    private int Parameters(ReadOnlySpan<byte> output)
    {
        var read = 0;
        for (; read < output.Length && output[read] is >= (byte)'0' and <= (byte)';'; read++)
        {
            if (!Count())
            {
                return read + 1;
            }
            var value = output[read];
            if (value <= '9')
            {
                _parameters.Digit(value - '0');
            }
            else if (value == ':' && State == ParserState.DeviceParameter)
            {
                break;
            }
            else
            {
                _parameters.Separate(value == ':');
            }
        }
        return read;
    }

    private int Put(ReadOnlySpan<byte> output)
    {
        var end = output.IndexOfAny(_notInString);
        var part = end < 0 ? output : output[..end];
        var kept = Math.Min(part.Length, LongestString - _stringLength);
        part[..kept].CopyTo(_string.AsSpan(_stringLength));
        _stringLength += kept;
        _stringTooLong |= kept < part.Length;
        return part.Length;
    }

    private int PutPicture(ReadOnlySpan<byte> output)
    {
        output = output[..Math.Min(output.Length, LongestPicturePart)];
        var end = output.IndexOfAny(_endsPicture);
        var part = end < 0 ? output : output[..end];
        handler.Picture(part);
        return part.Length;
    }

    /// <summary>Starts a string of any kind.</summary>
    /// <param name="at">Where it starts in the current write, whose length is added at the end.</param>
    private void BeginString(int at)
    {
        _stringLength = 0;
        _stringTooLong = false;
        _stringHadControls = false;
        _swallowed = -at;
    }

    private void Begin()
    {
        // ESC and the byte that introduces a control sequence.
        _sequenceLength = 2;
        _marker = _first = _second = '\0';
        _parameters.Clear();
    }

    /// <summary>Counts a byte; the final byte must still fit.</summary>
    /// <returns>False when the sequence is too long and will be ignored.</returns>
    private bool Count()
    {
        if (++_sequenceLength < LongestSequence)
        {
            return true;
        }
        State = InString ? ParserState.IgnoredString : ParserState.ControlIgnore;
        return false;
    }

    private void Collect(char value)
    {
        if (!Count())
        {
            return;
        }
        if (value >= '<')
        {
            _marker = value;
        }
        else if (_first == '\0')
        {
            _first = value;
        }
        else if (_second == '\0')
        {
            _second = value;
        }
        else
        {
            State =
                State == ParserState.ControlIntermediate
                    ? ParserState.ControlIgnore
                    : ParserState.EscapeIgnore;
        }
    }

    private SequenceName Name(byte final) => new(_marker, _first, _second, (char)final);

    private bool DispatchControl(SequenceName name)
    {
        var parameters = _parameters.View;
        if (parameters.HasSubparameters && name != new SequenceName('\0', '\0', '\0', 'm'))
        {
            return false;
        }
        handler.Control(name, parameters);
        return true;
    }
}
