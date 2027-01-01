using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Writes what the parser reports as one line per call, with adjacent text joined, and fails on a
/// call that breaks what <see cref="IParserHandler"/> promises.
/// </summary>
internal sealed class Recorder : IParserHandler
{
    private readonly List<string> _calls = [];
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _picture = new();
    private bool _inPicture;

    /// <summary>Decides after each call whether the parser returns; null never pauses.</summary>
    internal Func<bool>? Pause { get; init; }

    /// <summary>The length of each run of ASCII.</summary>
    internal List<int> Runs { get; } = [];

    public bool Paused => Pause?.Invoke() == true;

    /// <summary>Parses output in one call and gives the calls.</summary>
    internal static string Parse(string output) => Parse(Encoding.UTF8.GetBytes(output));

    /// <inheritdoc cref="Parse(string)"/>
    internal static string Parse(byte[] output)
    {
        var recorder = new Recorder();
        Assert.Equal(output.Length, new Parser(recorder).Write(output));
        return recorder.Calls();
    }

    /// <summary>The calls so far.</summary>
    internal string Calls()
    {
        EndText();
        // Without an end, what came so far.
        return string.Join('\n', _inPicture ? [.. _calls, _picture.ToString()] : _calls);
    }

    public void Print(ReadOnlySpan<byte> text)
    {
        Assert.False(_inPicture);
        Assert.InRange(text.Length, 1, Parser.LongestRun);
        Assert.False(text.ContainsAnyExceptInRange((byte)0x20, (byte)0x7E));
        Runs.Add(text.Length);
        _text.Append(Encoding.ASCII.GetString(text));
    }

    public void Print(int scalar)
    {
        Assert.False(_inPicture);
        Assert.True(scalar >= 0xA0, $"U+{scalar:X4} is not text");
        _text.Append(new Rune(scalar));
    }

    public void Execute(byte control)
    {
        Assert.True(control < 0x20 && control is not (0x1A or 0x1B));
        Add($"control {control:X2}");
    }

    public void Escape(SequenceName name)
    {
        Check(name, '0');
        Assert.Equal('\0', name.Marker);
        Add($"escape {Show(name)}");
    }

    public void Control(SequenceName name, Parameters parameters)
    {
        Check(name, '@');
        var groups = new List<string>();
        for (var i = 0; i < parameters.Count; i++)
        {
            var group = parameters.Group(i).ToArray();
            Assert.NotEmpty(group);
            Assert.Equal(group.Length == 1, parameters.TryGet(i, out var value));
            Assert.Equal(group.Length == 1 ? group[0] : 0, value);
            Assert.Equal(value == 0 ? 7 : value, parameters.Number(i, 7));
            groups.Add(string.Join(':', group));
        }
        Assert.Equal(groups.Any(group => group.Contains(':')), parameters.HasSubparameters);
        Assert.True(parameters.TryGet(parameters.Count, out var past) && past == 0);
        Assert.True(parameters.TryGet(-1, out var before) && before == 0);
        Assert.True(parameters.Group(parameters.Count).IsEmpty);
        Add($"sequence {Show(name)} {string.Join(';', groups)}");
    }

    public void SystemCommand(SystemCommand command)
    {
        var ending = (command.Bell ? "BEL" : "ST") + (command.HadControls ? " controls" : "");
        Add($"command {ending} {command.Number};{Collected(command.Text)}");
    }

    public void LongSystemCommand(int number) => Add($"long command {number}");

    public void SettingQuery(ReadOnlySpan<byte> setting) => Add($"query {Collected(setting)}");

    public void BeginPicture(Parameters parameters)
    {
        Assert.False(parameters.HasSubparameters);
        EndText();
        _picture.Append("picture ").AppendJoin(';', parameters.Values.ToArray()).Append(' ');
        _inPicture = true;
    }

    public void Picture(ReadOnlySpan<byte> data)
    {
        Assert.True(_inPicture);
        Assert.InRange(data.Length, 1, 128);
        Assert.False(data.ContainsAny("\a\u0018\u001A\e"u8));
        _picture.Append(Encoding.Latin1.GetString(data));
    }

    public void EndPicture(bool complete)
    {
        Assert.True(_inPicture);
        _inPicture = false;
        _calls.Add($"{_picture} {(complete ? "ends" : "canceled")}");
        _picture.Clear();
    }

    private static string Collected(ReadOnlySpan<byte> text)
    {
        Assert.InRange(text.Length, 0, Parser.LongestString);
        Assert.False(text.ContainsAnyInRange((byte)0, (byte)0x1F) || text.Contains((byte)0x7F));
        return Encoding.Latin1.GetString(text);
    }

    private static void Check(SequenceName name, char firstFinal)
    {
        Assert.True(name.Marker is '\0' or (>= '<' and <= '?'));
        Assert.True(name.First is '\0' or (>= ' ' and <= '/'));
        Assert.True(name.Second is '\0' or (>= ' ' and <= '/'));
        Assert.False(name.First == '\0' && name.Second != '\0');
        Assert.InRange(name.Final, firstFinal, '~');
    }

    private static string Show(SequenceName name) =>
        $"{name.Marker}{name.First}{name.Second}{name.Final}".Replace("\0", "");

    private void Add(string call)
    {
        Assert.False(_inPicture);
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
