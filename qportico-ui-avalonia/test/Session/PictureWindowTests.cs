using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.Terminal.Engine;
using QPortico.Ui.Platform;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Session;

/// <summary>Pictures from a scripted host in the main window, through our own engine.</summary>
public sealed class PictureWindowTests : IDisposable
{
    private const int _red = 0xff0000;

    private readonly PictureBudget _budget = new();
    private readonly WindowFixture _fixture;

    public PictureWindowTests() =>
        _fixture = new WindowFixture(terminals: new EngineEmulatorFactory(_budget));

    private MainWindow Window => _fixture.Window;

    private TerminalControl Terminal => _fixture.Terminal;

    private PictureCache Cache => (PictureCache)_fixture.Session.Pictures;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task A_picture_the_size_of_the_screen_paints_nothing_outside_the_terminal()
    {
        var shell = await Open();
        // A letter can reach a row of pixels above its cell, which would count as painted by the picture.
        shell.Send("\e[H\e[J");
        await Wait.Until(() => !Text().Contains("ready", StringComparison.Ordinal));
        var before = Capture();
        shell.Send("\e[?80h" + Red(4096, 4096));
        await Shows(columns: Terminal.Cells!.Value.Columns);

        var after = Capture();

        var changed = Changed(before, after);
        var font = Terminal.Font!;
        var origin = Terminal.TranslatePoint(Terminal.Origin, Window)!.Value;
        var cells = new Rect(
            origin,
            new Size(
                Terminal.Cells.Value.Columns * font.Width,
                Terminal.Cells.Value.Rows * font.Height
            )
        );
        Assert.Equal(cells, changed);
    }

    /// <summary>The panel stays as it is over a picture, so a program cannot change what it asks.</summary>
    [AvaloniaFact]
    public async Task A_question_is_over_a_picture()
    {
        var shell = await Open();
        await Window.Clipboard!.SetTextAsync("one\ntwo\n");
        _fixture.Choose(CommandId.Paste);
        await Wait.Until(() => _fixture.Session.Question is not null);
        Window.UpdateLayout();
        var panel = _fixture.Session.Question!.GetVisualDescendants().OfType<Border>().First();
        var before = Capture();

        shell.Send("\e[?80h" + Red(4096, 4096));
        await Shows(columns: Terminal.Cells!.Value.Columns);
        var after = Capture();

        // Without its round corners, beside which the terminal shows.
        var place = new Rect(
            panel.TranslatePoint(default, Window)!.Value,
            panel.Bounds.Size
        ).Deflate(panel.CornerRadius.TopLeft);
        Assert.True(place.Width > 100);
        for (var y = (int)place.Y + 1; y < (int)place.Bottom; y++)
        {
            for (var x = (int)place.X + 1; x < (int)place.Right; x++)
            {
                Assert.True(before.At(x, y) == after.At(x, y), $"{x},{y}");
            }
        }
        Assert.NotEqual(default, Changed(before, after));
    }

    [AvaloniaFact]
    public async Task A_hidden_tab_gives_its_pictures_back_and_shows_them_again()
    {
        var first = await Open();
        first.Send(Red(100, 100));
        await Shows();
        var (session, terminal, cache) = (_fixture.Session, Terminal, Cache);
        Assert.Equal(1, cache.Count);

        await Open();

        Assert.Equal(0, cache.Count);
        Assert.All(terminal.Frame!.Pictures, place => Assert.Null(place.Picture));
        Assert.DoesNotContain(_red, Capture().Colors);
        // What arrives meanwhile makes no bitmap either.
        first.Send("\e[H\e[J" + Red(50, 50) + "\e]2;done\a");
        await Wait.Until(() => session.Tab.Title == "done");
        Assert.Equal(0, cache.Count);
        Assert.Null(Assert.Single(terminal.Frame.Pictures).Picture);

        _fixture.Choose(CommandId.PreviousTab);
        Assert.Same(terminal, Terminal);
        await Wait.Until(() => terminal.Frame!.Pictures is [{ Picture.Width: 50 }]);
        Assert.Contains(_red, Capture().Colors);
        Assert.Equal(1, cache.Count);
    }

    /// <summary>
    /// The toolkit records what a control painted and keeps the bitmaps in that record. The record of a hidden
    /// tab has to go too, or its native memory stays.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(CommandId.PreviousTab)]
    [InlineData(CommandId.CloseTab)]
    public async Task The_toolkit_keeps_no_bitmap_of_a_tab_that_does_not_show(CommandId command)
    {
        await Open();
        var shell = await Open();
        shell.Send(Red(100, 100));
        await Shows();
        Assert.Contains(_red, Capture().Colors);
        var picture = Terminal.Frame!.Pictures[0].Picture!;
        var bitmap = Cache.Find(picture)!;
        // The toolkit hides its count of the references.
        const BindingFlags any =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var toolkit = typeof(Bitmap).GetProperty("PlatformImpl", any)!.GetValue(bitmap)!;
        using var mine = (IDisposable)
            toolkit.GetType().GetMethod("Clone", any)!.Invoke(toolkit, null)!;
        var count = toolkit.GetType().GetProperty("RefCount", any)!;
        // This one, the cache's and the toolkit's.
        Assert.InRange((int)count.GetValue(mine)!, 3, 9);

        _fixture.Choose(command);

        await Wait.Until(() =>
        {
            Assert.DoesNotContain(_red, Capture().Colors);
            return (int)count.GetValue(mine)! == 1;
        });
    }

    [AvaloniaFact]
    public async Task A_closed_tab_gives_everything_back()
    {
        var shell = await Open();
        shell.Send(Red(100, 100));
        await Shows();
        var (cache, terminal) = (Cache, Terminal);
        Assert.NotEqual(0, _budget.Used);

        _fixture.Choose(CommandId.CloseTab);

        Assert.Equal(0, cache.Count);
        Assert.All(terminal.Frame!.Pictures, place => Assert.Null(place.Picture));
        await Wait.Until(() => _budget.Used == 0);
    }

    [AvaloniaFact]
    public async Task The_window_gives_the_bitmaps_of_its_tabs_back()
    {
        var shell = await Open();
        shell.Send(Red(100, 100));
        await Shows();
        var cache = Cache;

        Window.CloseNow();

        Assert.Equal(0, cache.Count);
    }

    [AvaloniaFact]
    public async Task The_menu_stops_later_pictures_and_leaves_those_that_show()
    {
        var shell = await Open();
        shell.Send(Red(20, 20));
        await Shows();
        Assert.True(_fixture.Item(CommandId.Pictures).IsChecked);

        _fixture.Choose(CommandId.Pictures);
        // A size on its way to the host says that the terminal took the setting.
        await Wait.Until(() => shell.WaitingSizes > 0);
        shell.Send("\e[10H" + Red(20, 20) + "end");

        await Wait.Until(() => Text().Contains("end", StringComparison.Ordinal));
        Assert.False(_fixture.Item(CommandId.Pictures).IsChecked);
        Assert.Single(Terminal.Frame!.Pictures);
        Assert.Contains(_red, Capture().Colors);
    }

    [AvaloniaFact]
    public async Task A_copy_has_blanks_where_a_picture_is()
    {
        var shell = await Open();
        var cell = Terminal.Font!.Pixels;
        shell.Send($"\e[H\e[Ja{Red(2 * cell.Width, cell.Height)}\e[1;4Hb");
        await Shows();
        await Wait.Until(() => Text().StartsWith("a Picture  b", StringComparison.Ordinal));

        _fixture.Choose(CommandId.SelectAll);
        _fixture.Choose(CommandId.Copy);

        string? copied = null;
        await Wait.Until(async () =>
            (copied = await Window.Clipboard!.TryGetTextAsync())?.Length > 0
        );
        Assert.Equal("a  b", copied!.TrimEnd());
    }

    /// <summary>It covers the last rows: a new size would reach the program in the middle of its picture.</summary>
    [AvaloniaFact]
    public async Task A_picture_that_does_not_end_shows_a_notice_that_leaves_the_size()
    {
        var shell = await Open();
        var size = Terminal.Cells;
        var strip = _fixture.Session.FindControl<LiveArea>("StripArea")!;

        shell.Send("\ePq#1~");
        await Wait.Until(() => strip.IsOpen);

        Assert.Equal(
            Messages.Get(UiText.SessionPictureArriving),
            _fixture.Session.FindControl<SelectableTextBlock>("StripText")!.Text
        );
        AccessKeys.CheckControls(strip);
        Window.UpdateLayout();
        Assert.Equal(size, Terminal.Cells);
        WindowFixture.Click(
            strip.GetVisualDescendants().OfType<Button>().Single(each => each is not RepeatButton)
        );
        shell.Send("end");
        await Wait.Until(() => Text().Contains("end", StringComparison.Ordinal));
        await Wait.Until(() => !strip.IsOpen);
        Assert.Empty(Terminal.Frame!.Pictures);
    }

    private string Text() => TerminalPeer.Text(Terminal.Frame);

    private Task Shows(int columns = 1) =>
        Wait.Until(() =>
            Terminal.Frame!.Pictures is [{ Picture: not null } place] && place.Columns >= columns
        );

    private async Task<FakeShell> Open()
    {
        _fixture.Controller.Open(new("river", null));
        var connection = await Task.Run(_fixture.Ssh.NextConnection);
        var shell = await connection.Shell.Bounded();
        shell.Send("ready");
        await Wait.Until(() => Text().Contains("ready", StringComparison.Ordinal));
        // The strip that says "Connecting" is gone.
        await Wait.Until(() => !_fixture.Session.FindControl<LiveArea>("StripArea")!.IsOpen);
        // A picture that comes before the size of the window is cut at the old one.
        Window.UpdateLayout();
        await Wait.Until(() => Terminal.Frame!.Size == Terminal.Cells);
        return shell;
    }

    /// <summary>A filled red picture.</summary>
    private static string Red(int width, int height) =>
        $"\eP0;0q\"1;1;{width};{height}#0;2;100;0;0#0~\e\\";

    private Image Capture()
    {
        using var bitmap = Window.CaptureRenderedFrame()!;
        using var locked = bitmap.Lock();
        var data = new int[locked.RowBytes / 4 * locked.Size.Height];
        Marshal.Copy(locked.Address, data, 0, data.Length);
        var isBgra = locked.Format == Avalonia.Platform.PixelFormat.Bgra8888;
        return new Image(
            [
                .. data.Select(value =>
                    isBgra
                        ? value & 0xffffff
                        : ((value & 0xff) << 16) | (value & 0xff00) | ((value >> 16) & 0xff)
                ),
            ],
            locked.RowBytes / 4
        );
    }

    /// <summary>The smallest rectangle that holds every pixel that differs.</summary>
    private static Rect Changed(Image before, Image after)
    {
        var pixels = Enumerable
            .Range(0, before.Colors.Length)
            .Where(i => before.Colors[i] != after.Colors[i])
            .Select(i => (X: i % before.Stride, Y: i / before.Stride))
            .ToList();
        if (pixels.Count == 0)
        {
            return default;
        }
        var (left, top) = (pixels.Min(p => p.X), pixels.Min(p => p.Y));
        return new Rect(left, top, pixels.Max(p => p.X) + 1 - left, pixels.Max(p => p.Y) + 1 - top);
    }

    private sealed record Image(int[] Colors, int Stride)
    {
        internal int At(int x, int y) => Colors[(y * Stride) + x];
    }
}
