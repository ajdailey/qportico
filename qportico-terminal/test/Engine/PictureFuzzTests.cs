using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;
using static System.FormattableString;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Compares text, pictures and what changes them with <see cref="PictureModel"/>, in one write and byte
/// by byte. After each step the counts of the store must be those of the cells.
/// </summary>
public sealed class PictureFuzzTests
{
    private static readonly uint[] _colors = [0, 0xFFFF_0000, 0xFF00_FF00, 0xFF00_00FF];

    [Fact]
    public void Random_pictures_and_edits_agree_with_the_model()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var sent = 0L; sent < TestSettings.FuzzBytes / 32; )
        {
            var (columns, lines) = (random.Next(2, 14), random.Next(2, 7));
            var first = columns;
            var model = new PictureModel(columns, lines);
            TestScreen[] screens =
            [
                new(columns, lines, 100_000),
                new(columns, lines, 100_000, random.Next(1, 3000)),
            ];
            foreach (var screen in screens)
            {
                screen.Interpreter.Pictures.Cell = new CellPixels(
                    PictureModel.Side,
                    PictureModel.Side
                );
            }
            var history = new StringBuilder($"{columns} by {lines}");
            try
            {
                for (var step = 0; step < 60; step++)
                {
                    var output = Step(random, model);
                    if (output == null)
                    {
                        // The model does not join wrapped rows again, so the width changes once.
                        columns = columns == first ? random.Next(2, 14) : columns;
                        // Another number of rows, because the same size changes nothing.
                        lines = lines % 6 + random.Next(2, 6);
                        lines = lines > 7 ? lines - 6 : lines;
                        history.Append(CultureInfo.InvariantCulture, $" <{columns} by {lines}>");
                        Resize(model, screens, columns, lines);
                        output = Move(random, model);
                    }
                    history.Append(output.Replace("\e", "\\e"));
                    sent += output.Length;
                    screens[0].Write(output);
                    foreach (var value in Encoding.ASCII.GetBytes(output))
                    {
                        Assert.Equal(1, screens[1].WriteOnce([value]));
                    }
                    Compare(model, screens[0]);
                    screens[0].Check();
                    screens[1].Check();
                    Assert.True(screens[0].Shows(screens[1]), "Byte by byte gives another screen");
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Seed {seed}: {history}", exception);
            }
        }
    }

    private static void Resize(PictureModel model, TestScreen[] screens, int columns, int lines)
    {
        foreach (var screen in screens)
        {
            // With the cursor at the end no row is cut.
            screen.Write("\e[?47l\e[999;999H").Resize(columns, lines);
        }
        model.IsAlternate = false;
        model.Resize(columns, lines, screens[0].Kept.Count);
        foreach (var screen in screens)
        {
            screen.Write("\e[H");
        }
        model.MoveTo(0, 0);
        Compare(model, screens[0]);
    }

    /// <summary>Does something to the model and gives the output for it, or null for a new size.</summary>
    private static string? Step(SeededRandom random, PictureModel model)
    {
        var count = random.Next(1, 5);
        var (margins, line, column) = (model.Margins, model.Line, model.Column);
        switch (random.Next(25))
        {
            case 0 or 1:
                var text = new string(
                    (char)random.Next('a', 'z' + 1),
                    random.Next(1, model.Room + 1)
                );
                model.Print(text);
                // The cursor waits after the last column, so the next step starts elsewhere.
                return text + Move(random, model);
            case 2 or 3 or 4 or 5:
                return Move(random, model);
            case 6:
                model.Erase(line, column, model.Columns);
                return "\e[K";
            case 7:
                model.Erase(line, 0, column + 1);
                return "\e[1K";
            case 8:
                model.Erase(line, column, Math.Min(column + count, model.Columns));
                return Invariant($"\e[{count}X");
            case 9 when random.Next(3) == 0:
                model.Erase(line, column, model.Columns);
                model.EraseRows(line + 1, model.Lines);
                return "\e[J";
            case 10:
                model.InsertCells(count);
                return Invariant($"\e[{count}@");
            case 11:
                model.DeleteCells(count);
                return Invariant($"\e[{count}P");
            case 12:
                model.InsertRows(count);
                return Invariant($"\e[{count}L");
            case 13:
                count = Math.Min(count, margins.Bottom + 1 - line);
                model.DeleteRows(count);
                return Invariant($"\e[{Math.Max(count, 1)}M");
            case 14:
                count = Math.Min(count, margins.Bottom + 1 - margins.Top);
                model.Up(margins.Top, count);
                return Invariant($"\e[{count}S");
            case 15:
                model.Down(margins.Top, count);
                return Invariant($"\e[{count}T");
            case 16:
                model.Feed();
                return "\n";
            case 17:
                var insert = random.Next(2) == 0;
                model.MoveColumns(count, insert);
                return Invariant($"\e[{count}'{(insert ? '}' : '~')}");
            case 18:
                return Margins(random, model);
            case 19 when random.Next(3) == 0:
                model.IsAlternate = !model.IsAlternate;
                return model.IsAlternate ? "\e[?47h" : "\e[?47l";
            case 20 when random.Next(9) == 0:
                model.ClearKept();
                return "\e[3J";
            case 20 when random.Next(9) == 0:
                model.Reset();
                return "\ec";
            case 21 when random.Next(3) == 0:
                return null;
            case 22 when random.Next(2) == 0:
                model.StartsAtTop = !model.StartsAtTop && random.Next(3) == 0;
                model.EndsAfter = !model.EndsAfter;
                return $"\e[?80{(model.StartsAtTop ? 'h' : 'l')}\e[?8452{(model.EndsAfter ? 'h' : 'l')}";
            default:
                return Picture(random, model);
        }
    }

    private static string Move(SeededRandom random, PictureModel model)
    {
        model.MoveTo(random.Next(model.Lines), random.Next(model.Columns));
        return Invariant($"\e[{model.Line + 1};{model.Column + 1}H");
    }

    private static string Margins(SeededRandom random, PictureModel model)
    {
        model.MoveTo(0, 0);
        if (random.Next(2) == 0)
        {
            model.Margins = (0, model.Lines - 1, 0, model.Columns - 1);
            return "\e[?69l\e[r";
        }
        var (top, left) = (random.Next(model.Lines - 1), random.Next(model.Columns - 1));
        var bottom = random.Next(top + 1, model.Lines);
        var right = random.Next(left + 1, model.Columns);
        model.Margins = (top, bottom, left, right);
        return Invariant($"\e[?69h\e[{top + 1};{bottom + 1}r\e[{left + 1};{right + 1}s");
    }

    /// <summary>A picture whose pixels are blocks of random size, some of them transparent.</summary>
    private static string Picture(SeededRandom random, PictureModel model)
    {
        var (width, height) = (random.Next(1, 40), random.Next(1, random.Next(5, 60)));
        var fills = random.Next(4) == 0;
        var block = random.Next(1, 9);
        var blocks = random.GetItems(_colors, 100);
        var pixels = new uint[height][];
        for (var y = 0; y < height; y++)
        {
            pixels[y] =
            [
                .. Enumerable
                    .Range(0, width)
                    .Select(x => blocks[(x / block + y / block * 11) % 100]),
            ];
        }
        var data = new StringBuilder(Invariant($"\eP;{(fills ? 0 : 1)}q\"1;1;{width};{height}"));
        // Register 0 fills; it is set to the last color.
        data.Append("#0;2;0;0;100#1;2;100;0;0#2;2;0;100;0#3;2;0;0;100?$");
        for (var top = 0; top < height; top += 6)
        {
            for (var color = 1; color < _colors.Length; color++)
            {
                data.Append(CultureInfo.InvariantCulture, $"#{color}");
                for (var x = 0; x < width; x++)
                {
                    var bits = Enumerable
                        .Range(0, Math.Min(6, height - top))
                        .Sum(bit => pixels[top + bit][x] == _colors[color] ? 1 << bit : 0);
                    data.Append((char)('?' + bits));
                }
                data.Append('$');
            }
            data.Append('-');
        }
        if (fills)
        {
            pixels = [.. pixels.Select(row => row.Select(p => p == 0 ? _colors[3] : p).ToArray())];
        }
        // The cursor waits after the last column, so the next step starts elsewhere.
        var after = model.Place(pixels) ? Move(random, model) : "";
        return data + "\e\\" + after;
    }

    private static void Compare(PictureModel model, TestScreen screen)
    {
        var rows = new RowView();
        var all = model.IsAlternate ? model.Rows : [.. model.Kept, .. model.Rows];
        Assert.Equal((model.Line, model.Column), (screen.Screen.Line, screen.Screen.Column));
        Assert.Equal(all.Count, (int)(screen.Rows.End - screen.Rows.First));
        for (var number = 0; number < all.Count; number++)
        {
            screen.Rows.Read(screen.Rows.First + number, rows);
            for (var column = 0; column < model.Columns; column++)
            {
                var (text, pixels) = all[number][column];
                Assert.Equal(text == '\0' ? ' ' : text, screen.Show(rows.Cells.TextAt(column))[0]);
                var shown = Pixels(screen, rows.Cells.PartAt(column));
                if (!shown.AsSpan().SequenceEqual(pixels ?? new uint[shown.Length]))
                {
                    Assert.Fail($"Other pixels in row {number}, column {column}");
                }
            }
        }
    }

    private static uint[] Pixels(TestScreen screen, PicturePart part)
    {
        const int Side = PictureModel.Side;
        var pixels = new uint[Side * Side];
        if (part.Picture == 0)
        {
            return pixels;
        }
        var picture = screen.Pictures.Find(part.Picture);
        Assert.NotNull(picture);
        Span<ushort> numbers = stackalloc ushort[Side];
        for (var y = 0; y < Side; y++)
        {
            picture.Pixels.Read(part.Column * Side, part.Row * Side + y, numbers);
            for (var x = 0; x < Side; x++)
            {
                pixels[y * Side + x] = picture.Pixels.Colors[numbers[x]];
            }
        }
        return pixels;
    }
}
