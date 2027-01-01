using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// A second reading of the parser's rules, over complete output with look-ahead and patterns
/// instead of states. It gives the same lines as <see cref="Recorder"/>, so the two can be compared
/// on any output. The limits are written out here: a changed constant in the parser must fail.
/// </summary>
internal sealed partial class Model
{
    private readonly byte[] _output;
    private readonly List<string> _calls = [];
    private readonly StringBuilder _text = new();

    private Model(byte[] output) => _output = output;

    /// <summary>Gives the calls the parser must make.</summary>
    internal static string Parse(byte[] output)
    {
        var model = new Model(output);
        for (var at = 0; at < output.Length; )
        {
            at = model.Read(at);
        }
        model.EndText();
        return string.Join('\n', model._calls);
    }

    [GeneratedRegex(@"\A([ -/]{0,2})([0-~])\z")]
    private static partial Regex Escape();

    [GeneratedRegex(@"\A\[([<-?]?)([0-9:;]*)([ -/]{0,2})([@-~])\z")]
    private static partial Regex Control();

    [GeneratedRegex(@"\A([0-9]*)(?:;(.*))?\z", RegexOptions.Singleline)]
    private static partial Regex Command();

    /// <summary>What starts a picture, from <c>P</c> on; C0 and DEL can stand anywhere before the q.</summary>
    [GeneratedRegex(@"\GP([0-9;\x00-\x17\x19\x1C-\x1F\x7F]*)q([^\x07\x18\x1A\x1B]*)")]
    private static partial Regex Picture();

    private int Read(int at)
    {
        var value = _output[at];
        switch (value)
        {
            case 0x1B:
                return Sequence(at + 1);
            case 0x7F:
                return at + 1;
            case 0x1A:
                _text.Append('\u2426');
                return at + 1;
            case < 0x20:
                Execute(value);
                return at + 1;
        }
        var end = at;
        while (end < _output.Length && _output[end] is >= 0x20 and not 0x7F)
        {
            end++;
        }
        // The start of a character at the very end waits for the rest.
        var decoder = Encoding.UTF8.GetDecoder();
        var text = new char[end - at + 4];
        var length = decoder.GetChars(_output.AsSpan(at, end - at), text, end < _output.Length);
        _text.Append(
            text.AsSpan(0, length).ToString().Where(c => c is < '\x80' or > '\x9F').ToArray()
        );
        return end;
    }

    /// <summary>Reads what follows ESC and gives the position after it.</summary>
    private int Sequence(int at)
    {
        var body = "";
        for (; at < _output.Length; at++)
        {
            var value = _output[at];
            if (value is 0x1A or 0x1B or >= 0x80)
            {
                return at;
            }
            if (value == 0x18)
            {
                return at + 1;
            }
            if (value < 0x20)
            {
                Execute(value);
                continue;
            }
            if (value == 0x7F)
            {
                continue;
            }
            body += (char)value;
            if (body == "P" && ReadPicture(at) is { } end)
            {
                return end;
            }
            if (body is "]" or "P" or "X" or "^" or "_")
            {
                return String(at + 1, body);
            }
            if (body[0] == '[' ? body.Length > 1 && value >= '@' : value >= '0')
            {
                Dispatch(body);
                return at + 1;
            }
        }
        return at;
    }

    /// <summary>Reads a picture and gives the position after it, or null when there is none.</summary>
    private int? ReadPicture(int at)
    {
        var picture = Picture().Match(Encoding.Latin1.GetString(_output), at);
        var given = string.Concat(picture.Groups[1].Value.Where(c => c is >= '0' and <= ';'));
        // With ESC, P and q at most 1,024 bytes.
        if (!picture.Success || given.Length > 1021)
        {
            return null;
        }
        var values = given == "" ? "" : string.Join(';', given.Split(';').Select(Value));
        var end = at + picture.Length;
        var after = _output.AsSpan(end);
        var ending =
            after is [0x07, ..] or [0x1B, (byte)'\\', ..] ? " ends"
            : after is [] or [0x1B] ? ""
            : " canceled";
        Add($"picture {values} {picture.Groups[2]}{ending}");
        return end
            + after switch
            {
                [0x07, ..] or [0x18, ..] or [0x1B] => 1,
                [0x1B, (byte)'\\', ..] => 2,
                _ => 0,
            };
    }

    private void Dispatch(string body)
    {
        if (Escape().Match(body) is { Success: true } escape && body != "[")
        {
            Add($"escape {escape.Groups[1]}{escape.Groups[2]}");
        }
        if (Control().Match(body) is not { Success: true } control || body.Length > 1023)
        {
            return;
        }
        var name = $"{control.Groups[1]}{control.Groups[3]}{control.Groups[4]}";
        var parameters = control.Groups[2].Value;
        if (parameters.Contains(':') && name != "m")
        {
            return;
        }
        // Each part but the first starts with its separator.
        var parts = Regex
            .Split(parameters, "(?=[:;])")
            .Select(part =>
                part.Length == 0 || char.IsDigit(part[0]) ? Value(part) : part[0] + Value(part[1..])
            );
        // A separator at the start leaves the first parameter out.
        Add($"sequence {name} {(parameters == "" ? "" : string.Concat(parts))}");
    }

    private static string Value(string digits) =>
        digits == ""
            ? "0"
            : BigInteger
                .Min(65535, BigInteger.Parse(digits, CultureInfo.InvariantCulture))
                .ToString(CultureInfo.InvariantCulture);

    private int String(int at, string kind)
    {
        var end = at;
        while (
            end < _output.Length
            && _output[end] is not (0x18 or 0x1A or 0x1B)
            && !(kind == "]" && _output[end] == 0x07)
        )
        {
            end++;
        }
        var ends = end < _output.Length ? _output[end] : 0;
        var bell = ends == 0x07;
        if (ends != 0x1B && !bell || !bell && end + 1 == _output.Length)
        {
            return ends == 0x1B ? _output.Length
                : ends == 0x18 ? end + 1
                : end;
        }
        if (!bell && _output[end + 1] != '\\')
        {
            return end;
        }
        var text = Encoding.Latin1.GetString([
            .. _output[at..end].Where(value => value is >= 0x20 and not 0x7F),
        ]);
        if (kind == "]")
        {
            var kept = text.Length > 8192 ? text[..8192] : text;
            var command = Command().Match(kept);
            var given = BigInteger.Parse($"0{command.Groups[1]}", CultureInfo.InvariantCulture);
            var cut = text.Length > 8192 && !kept.Contains(';');
            var valid = command.Success && given <= 65535 && !cut;
            var number = valid ? given.ToString(CultureInfo.InvariantCulture) : "-1";
            var controls = _output[at..end].Any(value => value is < 0x20 or 0x7F);
            var ending = (bell ? "BEL" : "ST") + (controls ? " controls" : "");
            Add(
                text.Length > 8192
                    ? $"long command {number}"
                    : $"command {ending} {number};{(valid ? command.Groups[2].Value : "")}"
            );
        }
        if (kind == "P" && text.StartsWith("$q", StringComparison.Ordinal) && text.Length <= 8194)
        {
            Add($"query {text[2..]}");
        }
        return end + (bell ? 1 : 2);
    }

    private void Execute(byte control) => Add($"control {control:X2}");

    private void Add(string call)
    {
        EndText();
        _calls.Add(call);
    }

    private void EndText()
    {
        if (_text.Length > 0)
        {
            _calls.Add($"text {_text}");
            _text.Clear();
        }
    }
}
