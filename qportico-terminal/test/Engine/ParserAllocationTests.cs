using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class ParserAllocationTests
{
    [Theory]
    [InlineData("", "The quick brown fox jumps over the lazy dog\r\n")]
    [InlineData("", "漢字é\U0001F600e\u0301\u009B")]
    [InlineData("", "\e[1;38;5;20mx\e[4:3;38:2::1:2:3m\e[?25h\e[2 q\e(B\e7")]
    [InlineData("", "\e]2;title\a\e]4;1;?\e\\\eP$qm\e\\\e_G\e\\")]
    [InlineData("\e]2;", "endless")]
    [InlineData("\eP$q", "endless")]
    [InlineData("\e_", "endless")]
    [InlineData("\ePq", "endless")]
    [InlineData("", "\eP0;1q#1~\n\e\\\eP7q~\a\ePq~\e[m")]
    [InlineData("\e[", "1;2:3;")]
    [InlineData("\e[", "9")]
    [InlineData("\e[", " ")]
    [InlineData("\e", "#")]
    public void Parsing_allocates_nothing(string start, string repeated)
    {
        var output = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(repeated, 1000)));
        var handler = new Silent();
        var parser = new Parser(handler);
        parser.Write(Encoding.UTF8.GetBytes(start));
        parser.Write(output);

        // The runtime itself can allocate once, while it compiles; the parser would each round.
        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 20; i++)
            {
                WriteCut(parser, output);
            }
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, allocated);
        parser.Write("\e\\\e[0mx"u8);
        Assert.Equal('x', handler.Last);
    }

    /// <summary>Cuts characters and sequences at the end of a call.</summary>
    private static void WriteCut(Parser parser, ReadOnlySpan<byte> output)
    {
        for (var at = 0; at < output.Length; at += 777)
        {
            parser.Write(output[at..Math.Min(at + 777, output.Length)]);
        }
    }

    /// <summary>Keeps the last character only.</summary>
    private sealed class Silent : IParserHandler
    {
        internal int Last { get; private set; }

        public bool Paused => false;

        public void Print(ReadOnlySpan<byte> text) => Last = text[^1];

        public void Print(int scalar) => Last = scalar;

        public void Execute(byte control) { }

        public void Escape(SequenceName name) { }

        public void Control(SequenceName name, Parameters parameters) { }

        public void SystemCommand(SystemCommand command) { }

        public void LongSystemCommand(int number) { }

        public void SettingQuery(ReadOnlySpan<byte> setting) { }

        public void BeginPicture(Parameters parameters) { }

        public void Picture(ReadOnlySpan<byte> data) => Last = data[^1];

        public void EndPicture(bool complete) { }
    }
}
