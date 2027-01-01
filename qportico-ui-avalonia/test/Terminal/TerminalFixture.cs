using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>A terminal alone in a window.</summary>
internal sealed class TerminalFixture : IDisposable
{
    /// <summary>
    /// It names this system's fonts, as the traits under test can be another system's. Without a
    /// font it knows, the toolkit takes a proportional one, whose "H" reaches into the next cell.
    /// </summary>
    internal static readonly TerminalLook Look = new(
        Frames.Paper,
        new Rgb(0x0000ff),
        new Rgb(0xffff00),
        string.Join(',', OsTraits.Current.TerminalFonts),
        12
    );

    internal TerminalFixture(OsTraits? os = null)
    {
        Terminal = new TerminalControl(os ?? new LinuxTraits(), Input, Activity, Pictures);
        Terminal.SetLook(Look);
        Window = new Window
        {
            Width = 640,
            Height = 480,
            Content = Terminal,
        };
        Window.Show();
        Terminal.Focus();
        Input.Calls.Clear();
    }

    internal UiActivity Activity { get; } = new();

    internal RecordingInput Input { get; } = new();

    internal PictureCache Pictures { get; } = new();

    internal TerminalControl Terminal { get; }

    internal Window Window { get; }

    internal CellFont Font => Terminal.Font!;

    public void Dispose()
    {
        Window.Close();
        Pictures.Close();
    }

    /// <summary>Returns the middle of a cell.</summary>
    internal Point Cell(int column, int row) =>
        Terminal.Origin + new Point((column + 0.5) * Font.Width, (row + 0.5) * Font.Height);

    /// <summary>Paints a frame and returns its pixels.</summary>
    internal Pixels Paint(TerminalFrame frame)
    {
        Terminal.Show(frame);
        using var bitmap = Window.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("Not painted");
        using var locked = bitmap.Lock();
        var data = new int[locked.RowBytes / 4 * locked.Size.Height];
        Marshal.Copy(locked.Address, data, 0, data.Length);
        var isBgra = locked.Format == Avalonia.Platform.PixelFormat.Bgra8888;
        return new Pixels(data, locked.RowBytes / 4, isBgra, this);
    }
}

/// <summary>The pixels of a painted terminal.</summary>
internal sealed class Pixels(int[] data, int stride, bool isBgra, TerminalFixture fixture)
{
    /// <summary>Returns the color of a pixel of a cell.</summary>
    internal Rgb At(int column, int row, int x, int y)
    {
        var font = fixture.Font;
        var origin = fixture.Terminal.Origin * font.Scaling;
        var value = data[
            (((int)origin.Y + (row * font.PixelHeight) + y) * stride)
                + (int)origin.X
                + (column * font.PixelWidth)
                + x
        ];
        return Color(value);
    }

    private Rgb Color(int value) =>
        new(
            isBgra
                ? value & 0xffffff
                : ((value & 0xff) << 16) | (value & 0xff00) | ((value >> 16) & 0xff)
        );

    /// <summary>Returns the pixels outside a rectangle that differ from a color.</summary>
    internal IEnumerable<(int X, int Y)> Outside(Rect inside, Rgb paper)
    {
        for (var i = 0; i < data.Length; i++)
        {
            var (x, y) = (i % stride, i / stride);
            if (!inside.ContainsExclusive(new Point(x, y)) && Color(data[i]) != paper)
            {
                yield return (x, y);
            }
        }
    }

    /// <summary>Returns the pixels of a cell that differ from a color.</summary>
    internal IReadOnlyList<(int X, int Y)> Ink(int column, int row, Rgb paper)
    {
        var ink = new List<(int, int)>();
        for (var y = 0; y < fixture.Font.PixelHeight; y++)
        {
            for (var x = 0; x < fixture.Font.PixelWidth; x++)
            {
                if (At(column, row, x, y) != paper)
                {
                    ink.Add((x, y));
                }
            }
        }
        return ink;
    }
}
