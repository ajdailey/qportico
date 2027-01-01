using System.Text;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Compares random pictures with <see cref="SixelReference"/>, whole and in pieces with little work
/// per write.
/// </summary>
public sealed class SixelFuzzTests
{
    private const string Active = "!\"#$-;?@A~0123456789~~^_ \n\0\u007F\u00A9%:<=>abz";

    private static readonly int[] _widths = [1, 2, 63, 64, 65, 130, 4095, 4096];

    [Fact]
    public void Random_data_gives_the_pixels_of_the_reference()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        // The reference keeps an entry for each pixel, so it takes many times as long as a parser.
        for (var sent = 0L; sent < TestSettings.FuzzBytes / 8; )
        {
            var data = Generate(random);
            var parameters = Pick(random, "", "0;1", "0;0", "7;2;1", ";1");
            var width = _widths[random.Next(_widths.Length)];
            sent += data.Length;
            try
            {
                Compare(random, data, parameters, width);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"Seed {seed}, width {width}, parameters {parameters}, data "
                        + Convert.ToHexString(Encoding.Latin1.GetBytes(data)),
                    exception
                );
            }
        }
    }

    private static void Compare(SeededRandom random, string data, string parameters, int width)
    {
        var fills = parameters is not ("0;1" or ";1");
        var expected = SixelReference.Decode(data, fills, width);
        var output = Encoding.Latin1.GetBytes(
            $"\eP{parameters}q{data}{Pick(random, "\a", "\e\\")}"
        );
        var whole = new PictureProbe { MostWidth = width };
        var pieces = new PictureProbe(random.Next(1, 200)) { MostWidth = width };

        whole.Screen.Write(output);
        for (var at = 0; at < output.Length; )
        {
            var size = Math.Min(random.Next(1, 40), output.Length - at);
            at += pieces.Screen.WriteOnce(output.AsSpan(at, size));
        }

        foreach (var probe in new[] { whole, pieces })
        {
            Assert.Equal(expected == null ? 0 : 1, probe.Pictures.Count);
            if (expected is { } picture)
            {
                Assert.Equal(
                    (picture.Width, picture.Height),
                    (probe.Picture.Width, probe.Picture.Height)
                );
                Assert.True(
                    picture.Pixels.AsSpan().SequenceEqual(PictureProbe.Pixels(probe.Picture))
                );
            }
        }
    }

    private static string Generate(SeededRandom random)
    {
        var data = new StringBuilder();
        for (var parts = random.Next(1, 40); parts > 0; parts--)
        {
            data.Append(Part(random));
        }
        return data.ToString();
    }

    private static string Part(SeededRandom random) =>
        random.Next(12) switch
        {
            0 => new string(random.GetItems(Active.ToCharArray(), random.Next(1, 12))),
            1 => $"\"{Number(random)};1;{Number(random)};{Number(random)}",
            2 or 3 => $"#{Number(random)};2;{Percent(random)};{Percent(random)};{Percent(random)}",
            4 => $"#{Number(random)};1;{random.Next(362)};{Percent(random)};{Percent(random)}",
            5 => $"#{Number(random)}",
            6 or 7 => $"!{Number(random)}{Sixel(random)}",
            8 => Pick(random, "$", "-", "-", "-----------"),
            // Next to the last row.
            9 when random.Next(10) == 0 => new string('-', 680),
            _ => string.Concat(Enumerable.Range(0, random.Next(9)).Select(_ => Sixel(random))),
        };

    private static char Sixel(SeededRandom random) => (char)random.Next('?', '~' + 1);

    private static string Percent(SeededRandom random) =>
        random.Next(12) == 0 ? Pick(random, "", "101", "99999") : $"{random.Next(101)}";

    private static string Number(SeededRandom random) =>
        random.Next(16) switch
        {
            0 => Pick(random, "", "0", "1023", "1024", "4096", "4097", "65536", "99999999999"),
            1 => $"{random.Next(200)}",
            _ => $"{random.Next(12)}",
        };

    private static string Pick(SeededRandom random, params string[] choices) =>
        choices[random.Next(choices.Length)];
}
