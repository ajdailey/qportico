using Avalonia;
using Avalonia.Media;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Draws the box and block characters, U+2500 to U+259F, from whole pixels, so that neighbors join
/// whatever the font and the size.
/// </summary>
/// <param name="font">The font whose cells they fill.</param>
/// <param name="brushes">The brushes.</param>
internal sealed class BoxDrawing(CellFont font, BrushCache brushes)
{
    private const int _left = 0;
    private const int _right = 1;
    private const int _up = 2;
    private const int _down = 3;

    private const int _none = 0;
    private const int _thick = 2;
    private const int _double = 3;

    /// <summary>
    /// For U+2500 to U+257F, the arms to the left, right, top and bottom: 0 none, 1 thin, 2 thick,
    /// 3 double. Rounded corners and diagonals have none and are drawn apart.
    /// </summary>
    private const string _arms =
        "1100220000110022110022000011002211002200001100220101020101020202"
        + "1001200110022002011002100120022010102010102020200111021101210112"
        + "0122022102120222101120111021101210222021201220221101210112012201"
        + "1102210212022202111021101210221011202120122022201111211112112211"
        + "1121111211222121122121121212222122122122122222221100220000110022"
        + "3300003303010103030330011003300303100130033030101030303003110133"
        + "0333301110333033330111033303331011303330331111333333000000000000"
        + "0000000000000000100000100100000120000020020000021200001221000021";

    /// <summary>
    /// For U+2596 to U+259F, the filled quarters: 1 top left, 2 top right, 4 bottom left, 8 bottom
    /// right.
    /// </summary>
    private static readonly byte[] _quarters = [4, 8, 1, 13, 9, 7, 11, 2, 6, 14];

    private readonly int _width = font.PixelWidth;
    private readonly int _height = font.PixelHeight;
    private readonly int _line = font.PixelLine;
    private readonly int _gap = Math.Max(font.PixelLine, (int)Math.Round(font.PixelWidth / 6.0));
    private readonly Geometry?[] _corners = new Geometry?[4];

    /// <summary>Reports whether this class draws a character.</summary>
    /// <param name="text">The text of a cell.</param>
    internal static bool Covers(string text) => text is [>= '\u2500' and <= '\u259f'];

    /// <summary>Draws a character.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="character">The character.</param>
    /// <param name="color">Its color.</param>
    /// <param name="behind">The background, for the shades.</param>
    /// <param name="origin">The top left corner of the cell, on a pixel.</param>
    internal void Draw(DrawingContext context, char character, Rgb color, Rgb behind, Point origin)
    {
        var pen = new CellPen(context, brushes.Get(color), origin, font.Scaling);
        switch (character)
        {
            case >= '\u2591' and <= '\u2593':
                var shade = Mix(behind, color, (character - '\u2590') / 4.0);
                (pen with { Brush = brushes.Get(shade) }).Fill(0, 0, _width, _height);
                break;
            case >= '\u2580':
                DrawBlock(pen, character);
                break;
            case >= '\u256d' and <= '\u2570':
                DrawCorner(context, character - '\u256d', pen.Brush, origin);
                break;
            case >= '\u2571' and <= '\u2573':
                DrawDiagonals(context, character, pen.Brush, origin);
                break;
            case >= '\u2504' and <= '\u250b':
                DrawDashes(pen, character, character < '\u2508' ? 3 : 4);
                break;
            case >= '\u254c' and <= '\u254f':
                DrawDashes(pen, character, 2);
                break;
            default:
                for (var side = _left; side <= _down; side++)
                {
                    DrawArm(pen, character, side);
                }
                break;
        }
    }

    private static int Arm(char character, int side) =>
        _arms[((character - '\u2500') * 4) + side] - '0';

    /// <summary>
    /// Draws the arm of a side from the edge to the lines it meets in the middle. A line of a double
    /// arm ends at the near line of a double arm on its own side, so the space between stays open.
    /// </summary>
    private void DrawArm(CellPen pen, char character, int side)
    {
        var arm = Arm(character, side);
        if (arm == _none)
        {
            return;
        }
        var opposite = Arm(character, side ^ 1);
        var horizontal = side is _left or _right;
        var before = Arm(character, horizontal ? _up : _left);
        var after = Arm(character, horizontal ? _down : _right);
        if (arm == _double)
        {
            var center = Middle(horizontal ? _height : _width, _line);
            Stroke(pen, side, center - _gap, _line, End(side, opposite, before, after));
            Stroke(pen, side, center + _gap, _line, End(side, opposite, after, before));
            return;
        }
        var thickness = Thickness(arm);
        var end = (before == _double, after == _double) switch
        {
            (false, false) => End(side, opposite, before, after),
            _ when opposite != _none => (horizontal ? _width : _height) / 2,
            (true, true) => DoubleEnd(side, far: false),
            _ => DoubleEnd(side, far: true),
        };
        Stroke(pen, side, Middle(horizontal ? _height : _width, thickness), thickness, end);
    }

    /// <summary>Returns where an arm ends that has <paramref name="own"/> on its side.</summary>
    private int End(int side, int opposite, int own, int other)
    {
        var length = side is _left or _right ? _width : _height;
        if (own == _double)
        {
            return DoubleEnd(side, far: false);
        }
        if (own == _none && (other == _none || opposite != _none))
        {
            return length / 2;
        }
        if (own == _none && other == _double)
        {
            return DoubleEnd(side, far: true);
        }
        var thickness = Thickness(Math.Max(own, other == _double ? _none : other));
        var start = Middle(length, thickness);
        return side is _left or _up ? start + thickness : start;
    }

    /// <summary>Returns the end on the near or far line of a double arm, that line included.</summary>
    private int DoubleEnd(int side, bool far)
    {
        var start = Middle(side is _left or _right ? _width : _height, _line);
        return side is _left or _up
            ? start + (far ? _gap : -_gap) + _line
            : start + (far ? -_gap : _gap);
    }

    private void Stroke(CellPen pen, int side, int at, int thickness, int end)
    {
        switch (side)
        {
            case _left:
                pen.Fill(0, at, end, thickness);
                break;
            case _right:
                pen.Fill(end, at, _width - end, thickness);
                break;
            case _up:
                pen.Fill(at, 0, thickness, end);
                break;
            default:
                pen.Fill(at, end, thickness, _height - end);
                break;
        }
    }

    private static int Middle(int length, int thickness) => (length - thickness) / 2;

    private int Thickness(int arm) => arm == _thick ? (2 * _line) + 1 : _line;

    private void DrawDashes(CellPen pen, char character, int count)
    {
        var horizontal = Arm(character, _left) != _none;
        var thickness = Thickness(Math.Max(Arm(character, _left), Arm(character, _up)));
        var length = horizontal ? _width : _height;
        var at = Middle(horizontal ? _height : _width, thickness);
        for (var i = 0; i < count; i++)
        {
            var from = length * i / count;
            var dash = Math.Max(1, (length * (i + 1) / count) - from - Math.Max(1, _line));
            if (horizontal)
            {
                pen.Fill(from, at, dash, thickness);
            }
            else
            {
                pen.Fill(at, from, thickness, dash);
            }
        }
    }

    private void DrawBlock(CellPen pen, char character)
    {
        switch (character)
        {
            case '\u2580':
                pen.Fill(0, 0, _width, _height / 2);
                break;
            case <= '\u2588':
                var top = _height * ('\u2588' - character) / 8;
                // The lower half starts where the upper half ends.
                pen.Fill(0, top, _width, _height - top);
                break;
            case <= '\u258f':
                pen.Fill(0, 0, Math.Max(1, _width * ('\u2590' - character) / 8), _height);
                break;
            case '\u2590':
                pen.Fill(_width / 2, 0, _width - (_width / 2), _height);
                break;
            case '\u2594':
                pen.Fill(0, 0, _width, Math.Max(1, _height / 8));
                break;
            case '\u2595':
                var right = Math.Max(1, _width / 8);
                pen.Fill(_width - right, 0, right, _height);
                break;
            default:
                DrawQuarters(pen, _quarters[character - '\u2596']);
                break;
        }
    }

    private void DrawQuarters(CellPen pen, int quarters)
    {
        var (x, y) = (_width / 2, _height / 2);
        if ((quarters & 1) != 0)
        {
            pen.Fill(0, 0, x, y);
        }
        if ((quarters & 2) != 0)
        {
            pen.Fill(x, 0, _width - x, y);
        }
        if ((quarters & 4) != 0)
        {
            pen.Fill(0, y, x, _height - y);
        }
        if ((quarters & 8) != 0)
        {
            pen.Fill(x, y, _width - x, _height - y);
        }
    }

    /// <summary>Draws a rounded corner: 0 to 3 for the ones that open to the bottom right, bottom
    /// left, top left and top right.</summary>
    private void DrawCorner(DrawingContext context, int corner, IBrush brush, Point origin)
    {
        var geometry = _corners[corner] ??= Corner(right: corner is 0 or 3, down: corner is 0 or 1);
        using var moved = context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y));
        context.DrawGeometry(null, new Pen(brush, font.Line), geometry);
    }

    private StreamGeometry Corner(bool right, bool down)
    {
        var x = (Middle(_width, _line) + (_line / 2.0)) / font.Scaling;
        var y = (Middle(_height, _line) + (_line / 2.0)) / font.Scaling;
        var (edgeX, edgeY) = (right ? font.Width : 0, down ? font.Height : 0);
        var radius = Math.Min(Math.Abs(edgeX - x), Math.Abs(edgeY - y));
        var corner = new Point(x, y);
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(new Point(edgeX, y), isFilled: false);
        path.LineTo(new Point(x + (right ? radius : -radius), y));
        path.QuadraticBezierTo(corner, new Point(x, y + (down ? radius : -radius)));
        path.LineTo(new Point(x, edgeY));
        path.EndFigure(isClosed: false);
        return geometry;
    }

    private void DrawDiagonals(DrawingContext context, char character, IBrush brush, Point origin)
    {
        var pen = new Pen(brush, font.Line);
        var (right, bottom) = (origin.X + font.Width, origin.Y + font.Height);
        if (character != '\u2572')
        {
            context.DrawLine(pen, new Point(right, origin.Y), new Point(origin.X, bottom));
        }
        if (character != '\u2571')
        {
            context.DrawLine(pen, origin, new Point(right, bottom));
        }
    }

    private static Rgb Mix(Rgb from, Rgb to, double part)
    {
        return new Rgb(
            (Channel(from.R, to.R) << 16) | (Channel(from.G, to.G) << 8) | Channel(from.B, to.B)
        );

        int Channel(byte a, byte b) => (int)Math.Round(a + ((b - a) * part));
    }

    /// <summary>Fills rectangles of a cell, given in pixels.</summary>
    private readonly record struct CellPen(
        DrawingContext Context,
        IBrush Brush,
        Point Origin,
        double Scaling
    )
    {
        internal void Fill(int x, int y, int width, int height)
        {
            if (width > 0 && height > 0)
            {
                Context.FillRectangle(
                    Brush,
                    new Rect(
                        Origin.X + (x / Scaling),
                        Origin.Y + (y / Scaling),
                        width / Scaling,
                        height / Scaling
                    )
                );
            }
        }
    }
}
