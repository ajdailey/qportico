using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.Core.IO;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Terminal.Engine;
using QPortico.Ui.Platform;
using QPortico.Ui.Terminal;
using MouseButton = Avalonia.Input.MouseButton;

namespace QPortico.Ui.Tests.Session;

/// <summary>
/// Copy Picture and Save Picture As, from the menus to the clipboard and the file, with our own engine. The
/// clipboard is the one of the headless platform.
/// </summary>
public sealed class PictureCommandTests : IDisposable
{
    private readonly WindowFixture _fixture;
    private readonly FakeStorage _storage = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("qportico-png-").FullName;

    public PictureCommandTests()
        : this(new LinuxTraits()) { }

    private PictureCommandTests(OsTraits os)
    {
        _fixture = new WindowFixture(os, new EngineEmulatorFactory(new PictureBudget()));
        Window.Desktop.Storage = () => _storage;
    }

    private MainWindow Window => _fixture.Window;

    private TerminalControl Terminal => _fixture.Terminal;

    private ContextMenu Menu =>
        _fixture.Session.FindControl<Decorator>("TerminalHost")!.ContextMenu!;

    private Menu Bar => Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

    private string? Notice => Window.FindControl<TextBlock>("NoticeText")!.Text;

    public void Dispose()
    {
        _fixture.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The host removes the picture under the pointer and draws another in its place.</summary>
    [AvaloniaFact]
    public async Task The_picture_under_the_pointer_is_copied_whatever_the_host_does_meanwhile()
    {
        var shell = await Open();
        shell.Send(Draw(1, 1, 30, 40) + Draw(1, 40, 20, 20));
        await Shows(30, 20);
        var first = Terminal.Frame!.Pictures.Single(place => place.Picture!.Width == 30).Picture!;

        RightClick(column: 1, row: 1);
        Assert.True(Menu.IsOpen);
        Assert.True(MenuItem(CommandId.CopyPicture).IsEnabled);
        Assert.True(MenuItem(CommandId.SavePicture).IsEnabled);
        shell.Send("\e[2J" + Draw(1, 1, 50, 50));
        await Shows(50);
        Click(MenuItem(CommandId.CopyPicture));

        Assert.Equal(Pixels(first), (await Copied()).Pixels);
        // The menu holds nothing any more.
        Menu.Close();
        Assert.Equal(50, _fixture.Session.Picture!.Width);
    }

    [AvaloniaFact]
    public async Task Beside_the_pictures_the_context_menu_offers_neither()
    {
        var shell = await Open();
        shell.Send(Draw(3, 1, 30, 40));
        await Shows(30);

        RightClick(column: 60, row: 1);

        Assert.True(Menu.IsOpen);
        Assert.False(MenuItem(CommandId.CopyPicture).IsEnabled);
        Assert.False(MenuItem(CommandId.SavePicture).IsEnabled);
        Assert.True(MenuItem(CommandId.Copy).IsEnabled);
        Menu.Close();
        // The menu bar means the picture that shows.
        Assert.True(_fixture.Item(CommandId.CopyPicture).IsEnabled);
    }

    /// <summary>The edge around the cells belongs to no cell, though it is nearest to one with a picture.</summary>
    [AvaloniaFact]
    public async Task The_edge_of_the_terminal_is_no_picture()
    {
        var shell = await Open();
        shell.Send(Draw(1, 1, 30, 40));
        await Shows(30);

        Assert.NotNull(Terminal.PictureAt(Terminal.Origin));
        Assert.Null(Terminal.PictureAt(new Point(Terminal.Origin.X, Terminal.Origin.Y - 1)));
        Assert.Null(Terminal.PictureAt(new Point(Terminal.Origin.X - 1, Terminal.Origin.Y)));
    }

    [AvaloniaFact]
    public async Task The_menu_key_and_the_menu_bar_mean_the_lowest_picture_of_when_the_menu_opened()
    {
        var shell = await Open();
        shell.Send(Draw(5, 1, 20, 20) + Draw(1, 1, 30, 40));
        await Shows(20, 30);

        Window.KeyPressQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.ContextMenu, RawInputModifiers.None);
        Assert.True(Menu.IsOpen);
        Assert.Equal(20, _fixture.Session.Picture!.Width);
        Assert.True(MenuItem(CommandId.CopyPicture).IsEnabled);
        Menu.Close();
        await Wait.Until(() => Terminal.IsFocused);

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Assert.True(Bar.IsOpen);
        shell.Send("\e[2J" + Draw(1, 1, 50, 50));
        await Shows(50);
        Assert.Equal(20, _fixture.Session.Picture.Width);
        Window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.None);

        Assert.Equal(20, (await Copied()).Width);
        await Wait.Until(() => !Bar.IsOpen);
        Assert.Equal(50, _fixture.Session.Picture.Width);
    }

    /// <summary>A command of the menu can select another tab before the menu closes.</summary>
    [AvaloniaFact]
    public async Task A_tab_left_through_the_menu_holds_no_picture()
    {
        await Open();
        var shell = await Open();
        shell.Send(Draw(1, 1, 30, 30));
        await Shows(30);
        var session = _fixture.Session;
        Bar.Open();
        Assert.Equal(30, session.Picture!.Width);

        _fixture.Choose(CommandId.PreviousTab);
        Bar.Close();

        Assert.Null(session.Picture);
        Assert.False(_fixture.Item(CommandId.CopyPicture).IsEnabled);
    }

    /// <summary>The file has every pixel of the picture, also those its cells do not show.</summary>
    [AvaloniaFact]
    public async Task The_saved_file_opens_and_has_every_pixel_and_no_name_of_the_host()
    {
        var shell = await Open();
        shell.Send("\e]2;host title\a" + Draw(1, 1, 33, 41));
        await Shows(33);
        var picture = _fixture.Session.Picture!;
        _storage.Answer = Path.Combine(_folder, "mine.png");

        _fixture.Choose(CommandId.SavePicture);
        await Wait.Until(() =>
            Notice == Messages.Format(UiText.NoticePictureSaved, _storage.Answer)
        );

        using var opened = new Bitmap(_storage.Answer);
        Assert.Equal(Pixels(picture), Pixels(opened));
        Assert.Contains(0u, Pixels(opened));
        Assert.Contains(0xFFFF0000, Pixels(opened));
        var options = _storage.Options!;
        Assert.StartsWith("picture-2", options.SuggestedFileName, StringComparison.Ordinal);
        Assert.Null(options.SuggestedStartLocation);
        Assert.Empty(_fixture.Log);
    }

    /// <summary>
    /// On Linux the toolkit adds an extension after the question, so the dialog must get none to add.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("linux")]
    [InlineData("windows")]
    [InlineData("mac")]
    public async Task The_dialog_asks_about_the_file_it_returns(string system)
    {
        OsTraits os = system switch
        {
            "linux" => new LinuxTraits(),
            "windows" => new WindowsTraits(),
            _ => new MacTraits(),
        };
        var storage = new FakeStorage();
        var desktop = new Desktop(
            Window,
            os,
            new UiTasks(_fixture.Activity, _fixture.Logs.CreateLogger("test")),
            _fixture.Activity
        )
        {
            Storage = () => storage,
        };
        var answered = false;

        desktop.AskPictureFile("a.png", path => answered = path is null, Fail);
        await Wait.Until(() => answered);

        var options = storage.Options!;
        Assert.True(options.ShowOverwritePrompt);
        var type = Assert.Single(options.FileTypeChoices!);
        Assert.Equal(["image/png"], type.MimeTypes);
        Assert.Equal(system == "linux" ? null : "png", options.DefaultExtension);
        Assert.Equal(system == "linux" ? null : ["*.png"], type.Patterns);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_dialog_that_fails_or_gives_no_local_file_is_told(bool throws)
    {
        var shell = await Open();
        shell.Send(Draw(1, 1, 10, 10));
        await Shows(10);
        _storage.Place = new Uri("smb://server.example/share/a.png");
        _storage.Throws = throws;

        _fixture.Choose(CommandId.SavePicture);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticePictureFailed));
        Assert.Contains("The UI task save-dialog failed", Assert.Single(_fixture.Log), Ordinal);
    }

    /// <summary>Everything a program can ask a terminal for a copy, a file or a menu with.</summary>
    [AvaloniaFact]
    public async Task No_output_copies_or_saves()
    {
        var shell = await Open();
        await Window.Clipboard!.SetTextAsync("mine");

        shell.Send(
            Draw(1, 1, 10, 10)
                + "\e]52;c;aG9zdA==\a\e]1337;File=name=YQ==;size=1:YQ==\a\e]1337;Copy=:YQ==\a"
                + "\e]5522;type=write\a\e_Ga=T,f=100;YQ==\e\\\e[5i\e[4i\e[i\e]99;;x\a\e[8;1;1t"
                + "\e[20;1Hlast"
        );
        await Wait.Until(() =>
            TerminalPeer.Text(Terminal.Frame).Contains("last", StringComparison.Ordinal)
        );

        Assert.Equal("mine", await Window.Clipboard!.TryGetTextAsync());
        Assert.Null(_storage.Options);
        Assert.False(Menu.IsOpen);
    }

    /// <summary>Windows programs take a bitmap. It is native memory, so it goes when something else is copied.</summary>
    [AvaloniaFact]
    public async Task On_Windows_the_clipboard_gets_a_bitmap_that_goes_with_the_next_copy()
    {
        var window = _fixture.Window;
        var desktop = Desktop(new WindowsTraits());
        var picture = new FakePicture(7, 5, CellPixels.Standard, Mixed);
        var next = new FakePicture(2, 2, CellPixels.Standard);

        desktop.CopyPicture(desktop.PreparePicture(picture, default), Fail);
        var bitmap = (await window.Clipboard!.TryGetBitmapAsync())!;
        Assert.Equal(Pixels(picture), Pixels(bitmap));
        desktop.CopyPicture(desktop.PreparePicture(next, default), Fail);

        Assert.True(IsFreed(bitmap));
        var second = (await window.Clipboard!.TryGetBitmapAsync())!;
        Assert.False(IsFreed(second));
        desktop.CopyText("text", Fail, App.View.ClipboardKind.Primary);
        Assert.False(IsFreed(second));
        desktop.CopyText("text", Fail, App.View.ClipboardKind.Clipboard);
        await Wait.Until(() => IsFreed(second));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_clipboard_that_refuses_frees_the_bitmap_and_is_told(bool missing)
    {
        var desktop = Desktop(new WindowsTraits());
        desktop.Clipboards = _ => missing ? null : throw new InvalidOperationException("mock");
        var prepared = desktop.PreparePicture(new FakePicture(1, 1, CellPixels.Standard), default);
        var failed = false;

        desktop.CopyPicture(prepared, () => failed = true);

        await Wait.Until(() => failed);
        var bitmap = (Bitmap)prepared.GetType().GetProperty("Bitmap")!.GetValue(prepared)!;
        Assert.True(IsFreed(bitmap));
    }

    /// <summary>Another program reads our file: the toolkit's reader, which is not ours.</summary>
    [AvaloniaTheory]
    [InlineData(1, 1)]
    [InlineData(4096, 1)]
    [InlineData(1, 4096)]
    [InlineData(4096, 4096)]
    [InlineData(61, 47)]
    public void Another_reader_finds_the_same_pixels(int width, int height)
    {
        var picture = new FakePicture(width, height, CellPixels.Standard, Mixed);
        using var file = new MemoryStream();

        PngWriter.Write(picture, file, TestContext.Current.CancellationToken);

        file.Position = 0;
        using var opened = new Bitmap(file);
        Assert.Equal(new PixelSize(width, height), opened.PixelSize);
        Assert.True(Pixels(picture).AsSpan().SequenceEqual(Pixels(opened)));
    }

    private static void Fail() => Assert.Fail("The call failed");

    private const StringComparison Ordinal = StringComparison.Ordinal;

    private static uint Mixed(int x, int y) =>
        (x + y) % 3 == 1 ? 0 : 0xFF000000 | ((uint)((x * 7919) + (y * 104729)) & 0xFFFFFF);

    private Desktop Desktop(OsTraits os) =>
        new(
            Window,
            os,
            new UiTasks(_fixture.Activity, _fixture.Logs.CreateLogger("test")),
            _fixture.Activity
        );

    /// <summary>A red picture whose right half is not painted, at a place counted from 1.</summary>
    private static string Draw(int row, int column, int width, int height)
    {
        var bands = (height + 5) / 6;
        var last = (char)(63 + (1 << (height - (6 * (bands - 1)))) - 1);
        var line = $"!{width / 2}";
        return $"\e[{row};{column}H\eP0;1q\"1;1;{width};{height}#1;2;100;0;0#1"
            + string.Concat(Enumerable.Repeat(line + "~-", bands - 1))
            + line
            + last
            + "\e\\";
    }

    private Task Shows(params int[] widths) =>
        Wait.Until(() =>
            Terminal
                .Frame!.Pictures.Where(place => place.Picture is not null)
                .Select(place => place.Picture!.Width)
                .Order()
                .SequenceEqual(widths.Order())
        );

    private void RightClick(int column, int row)
    {
        var font = Terminal.Font!;
        var place = Terminal.TranslatePoint(
            Terminal.Origin + new Point((column - 0.5) * font.Width, (row - 0.5) * font.Height),
            Window
        )!;
        Window.MouseDown(place.Value, MouseButton.Right);
        Window.MouseUp(place.Value, MouseButton.Right);
    }

    private CommandMenuItem MenuItem(CommandId command) =>
        Menu.Items.OfType<CommandMenuItem>().Single(item => item.Id == command);

    private static void Click(MenuItem item) =>
        item.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));

    /// <summary>Waits for a picture on the clipboard and reads it as another program does.</summary>
    private async Task<(int Width, uint[] Pixels)> Copied()
    {
        var format = DataFormat.CreateBytesPlatformFormat("image/png");
        byte[]? file = null;
        await Wait.Until(async () =>
            (file = await Window.Clipboard!.TryGetValueAsync(format)) is not null
        );
        using var stream = new MemoryStream(file!);
        using var bitmap = new Bitmap(stream);
        return (bitmap.PixelSize.Width, Pixels(bitmap));
    }

    private static uint[] Pixels(TerminalPicture picture)
    {
        var pixels = new uint[picture.Width * picture.Height];
        picture.CopyTo(pixels);
        return pixels;
    }

    /// <summary>The pixels as 0xAARRGGBB. Each is opaque or 0, so a multiplied alpha changes none.</summary>
    private static uint[] Pixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var values = new int[size.Width * size.Height];
        var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(
                new PixelRect(size),
                pinned.AddrOfPinnedObject(),
                values.Length * sizeof(int),
                size.Width * sizeof(int)
            );
        }
        finally
        {
            pinned.Free();
        }
        var isBgra = bitmap.Format == PixelFormat.Bgra8888;
        Assert.True(isBgra || bitmap.Format == PixelFormat.Rgba8888);
        return
        [
            .. values.Select(value =>
                isBgra
                    ? (uint)value
                    : ((uint)value & 0xFF00FF00)
                        | (((uint)value & 0xFF) << 16)
                        | (((uint)value >> 16) & 0xFF)
            ),
        ];
    }

    private static bool IsFreed(Bitmap bitmap)
    {
        try
        {
            return bitmap.PixelSize == default;
        }
        catch (ObjectDisposedException)
        {
            // What a freed bitmap throws is the answer.
            return true;
        }
    }

    private async Task<FakeShell> Open()
    {
        _fixture.Controller.Open(new("river", null));
        var connection = await Task.Run(_fixture.Ssh.NextConnection);
        var shell = await connection.Shell.Bounded();
        shell.Send("ready\e[?25l");
        await Wait.Until(() =>
            TerminalPeer.Text(Terminal.Frame).Contains("ready", StringComparison.Ordinal)
        );
        // A picture sent before the terminal has the size of the window is cut at 80 columns.
        Window.UpdateLayout();
        await Wait.Until(() => Terminal.Frame!.Size == Terminal.Cells);
        return shell;
    }
}
