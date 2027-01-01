using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>How the parser finds a picture and its end.</summary>
public sealed class ParserPictureTests
{
    public static readonly TheoryData<string, string> Cases = new()
    {
        { "\ePq\e\\\eP;1;q~\e\\x", "picture   ends|picture 0;1;0 ~ ends|text x" },
        { "\ePq#0\n\0\u007F é\ax\e\\", "picture  #0\n\0\u007F \u00C3\u00A9 ends|text x|escape \\" },
        { "\eP0\n;\u007F1q~\e\\", "picture 0;1 ~ ends" },
        {
            "\ePq~\u0018x\ePq~\u001Ax",
            "picture  ~ canceled|text x|picture  ~ canceled|text \u2426x"
        },
        { "\ePq~\e[1mx", "picture  ~ canceled|sequence m 1|text x" },
        { "\ePq~\e\n\\", "picture  ~ canceled|control 0A|escape \\" },
        { "\ePq~\e\e\\x", "picture  ~ canceled|escape \\|text x" },
        { "\ePq~\eéx", "picture  ~ canceled|text éx" },
        {
            "\ePq~\e\u0018x\ePq~\e\u001Ax",
            "picture  ~ canceled|text x|picture  ~ canceled|text \u2426x"
        },
        { "\ePq~\e]2;a\a", "picture  ~ canceled|command BEL 2;a" },
        { "\ePq~\ePq?", "picture  ~ canceled|picture  ?" },
        { "\eP?q~\e\\\eP0:1q~\e\\\eP:q~\e\\\eP1$q~\e\\\eP q~\e\\\eP1 q~\e\\x", "text x" },
        { "\eP1\aq~\e\\", "picture 1 ~ ends" },
        { "\e_G\aa\e\\\e^b\e\\\eXc\e\\x\e_d\u0018x\e_e\e[1mx", "text xx|sequence m 1|text x" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Pictures_give_these_calls(string output, string calls)
    {
        Assert.Equal(calls.Replace('|', '\n'), Recorder.Parse(output));
        ParserTests.Compare(Encoding.UTF8.GetBytes(output));
    }

    /// <summary>Each call of the handler ends a write, but not the end of a canceled picture.</summary>
    [Theory]
    [InlineData("\ePq~\e\\x", "3,1,2,1")]
    [InlineData("\ePq~\ax", "3,1,1,1")]
    [InlineData("\ePq~\u0018x", "3,1,2")]
    [InlineData("\ePq~\e[mx", "3,1,3,1")]
    public void A_picture_can_be_paused(string output, string lengths)
    {
        var parser = new Parser(new Recorder { Pause = () => true });
        var read = new List<int>();

        for (
            var rest = Encoding.UTF8.GetBytes(output).AsSpan();
            !rest.IsEmpty;
            rest = rest[read[^1]..]
        )
        {
            read.Add(parser.Write(rest));
        }

        Assert.Equal(lengths, string.Join(',', read));
    }

    [Theory]
    [InlineData("\ePq~", "picture  ~ canceled")]
    [InlineData("\ePq~\e", "picture  ~ canceled")]
    [InlineData("\eP1", "")]
    [InlineData("\ePq~\e\\", "picture  ~ ends")]
    public void Ending_a_string_cancels_its_picture_once(string open, string calls)
    {
        var recorder = new Recorder();
        var parser = new Parser(recorder);
        parser.Write(Encoding.UTF8.GetBytes(open));

        parser.EndString();
        parser.EndString();

        Assert.Equal(ParserState.Ground, parser.State);
        Assert.Equal(calls, recorder.Calls());
    }
}
