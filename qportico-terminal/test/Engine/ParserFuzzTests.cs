using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Compares the parser with the model on random output, cut and paused at random places.
/// <see cref="Recorder"/> checks each call.
/// </summary>
public sealed class ParserFuzzTests
{
    private const string Finals = "@ABCHJKmhlprqtuz~";

    /// <summary>The bytes that change a state, so random output reaches every one often.</summary>
    private static readonly byte[] _active =
    [
        .. "\e\e\e\e[[]P_^X\\\\\a\u0018\u001A\0\n\u007F$q;:?>= !09mAé漢\U0001F600"u8,
        0x9B,
        0x9C,
        0xC2,
        0xE6,
        0xF0,
        0xFF,
    ];

    [Fact]
    public void Random_output_gives_the_calls_of_the_model()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var sent = 0L; sent < TestSettings.FuzzBytes; )
        {
            var output = Generate(random);
            sent += output.Length;
            try
            {
                ParserTests.Compare(output);
                Assert.Equal(Recorder.Parse(output), ParsePieces(output, random));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"Seed {seed}, output {Convert.ToHexString(output)}",
                    exception
                );
            }
        }
    }

    private static string ParsePieces(byte[] output, SeededRandom random)
    {
        var recorder = new Recorder { Pause = () => random.Next(4) == 0 };
        var parser = new Parser(recorder);
        var longest = random.Next(4) == 0 ? 3 : 300;
        for (var at = 0; at < output.Length; )
        {
            var piece = output.AsSpan(
                at,
                Math.Min(random.Next(1, longest + 1), output.Length - at)
            );
            var read = parser.Write(piece);
            Assert.InRange(read, 1, piece.Length);
            at += read;
        }
        return recorder.Calls();
    }

    private static byte[] Generate(SeededRandom random)
    {
        var output = new List<byte>();
        for (var parts = random.Next(1, 30); parts > 0; parts--)
        {
            var part = Part(random);
            // Most sequences stay whole; the others are cut, or get a byte that does not belong.
            switch (random.Next(8))
            {
                case 0:
                    part = part[..random.Next(part.Length)];
                    break;
                case 1:
                    var at = random.Next(part.Length + 1);
                    part = [.. part[..at], _active[random.Next(_active.Length)], .. part[at..]];
                    break;
            }
            output.AddRange(part);
        }
        return [.. output];
    }

    private static byte[] Part(SeededRandom random)
    {
        switch (random.Next(10))
        {
            case 0:
                return random.Bytes(random.Next(1, 40));
            case 1:
            case 2:
                return random.GetItems(_active, random.Next(1, 40));
            case 3:
                return Encoding.UTF8.GetBytes(
                    $"text é漢\U0001F600{(char)random.Next(0x20, 0x3000)}"
                );
            case 4:
                return Encoding.UTF8.GetBytes(
                    $"\e{Pick(random, "", "#", "(", " %", "###")}{(char)random.Next(0x30, 0x7F)}"
                );
            case 5:
                var start = Pick(random, "\e]", "\eP$q", "\e_", "\eP", "\e]2;");
                return Encoding.UTF8.GetBytes(
                    start
                        + new string('a', Length(random, 8192))
                        + Pick(random, "\a", "\e\\", "\e", "")
                );
            case 9:
                var first = new string(random.Next(2) == 0 ? ';' : '1', Length(random, 1021));
                return Encoding.UTF8.GetBytes(
                    $"\eP{Pick(random, "", "0;1", first)}q{new string('~', Length(random, 1024))}"
                        + Pick(random, "\a", "\e\\", "\e\\", "\e", "\u0018", "")
                );
            case 6:
                // Around the longest sequence.
                return Encoding.UTF8.GetBytes(
                    $"\e[{new string(random.Next(2) == 0 ? '0' : ';', Length(random, 1021))}7m"
                );
            default:
                var parameters = string.Concat(
                    Enumerable
                        .Range(0, random.Next(random.Next(8) == 0 ? 40 : 6))
                        .Select(_ =>
                            Pick(random, "", "0", "1", "38", "70000") + Pick(random, ";", ";", ":")
                        )
                );
                return Encoding.UTF8.GetBytes(
                    $"\e[{Pick(random, "", "", "?", ">")}{parameters}{random.Next(100)}"
                        + $"{Pick(random, "", "", "", "$", " ", "!\"", "!!!")}"
                        + Finals[random.Next(Finals.Length)]
                );
        }
    }

    /// <summary>A length that is mostly short and at times next to a limit.</summary>
    private static int Length(SeededRandom random, int limit) =>
        random.Next(6) == 0 ? limit + random.Next(-4, 5) : random.Next(20);

    private static string Pick(SeededRandom random, params string[] choices) =>
        choices[random.Next(choices.Length)];
}
