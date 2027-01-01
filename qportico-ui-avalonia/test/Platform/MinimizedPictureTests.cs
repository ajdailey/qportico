using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>What a minimized window shows. Only Windows and macOS show the pictures themselves.</summary>
[Collection(nameof(WholeProgram))]
public sealed class MinimizedPictureTests : IDisposable
{
    private const uint _thumbnail = 0x0323;
    private const uint _livePreview = 0x0326;

    /// <summary>The next test starts as the program does on Linux.</summary>
    public void Dispose()
    {
        MinimizedPicture.IsOn = false;
        MinimizedPicture.Use(null, NullLogger.Instance);
    }

    /// <summary>Every kind of window of the program. One that is new is found here by itself.</summary>
    [AvaloniaFact]
    public void Each_window_that_opens_gets_the_picture()
    {
        var kinds = typeof(MainWindow)
            .Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Window)) && !type.IsAbstract)
            .ToList();
        Assert.Contains(typeof(TextWindow), kinds);
        Assert.Contains(typeof(AboutDialog), kinds);
        var picture = Use(new FakePicture { IsAlways = true });

        foreach (var kind in kinds)
        {
            // Each has a constructor for the designer.
            var window = (Window)Activator.CreateInstance(kind)!;
            window.Show();
            Assert.Same(window, picture.Windows[^1]);
            Assert.Contains(window, picture.On);
            (window as MainWindow)?.CloseNow();
            window.Close();
        }

        Assert.Equal(kinds.Count, picture.Windows.Count);
    }

    /// <summary>The system shows no picture of a dialog before it has this one.</summary>
    [AvaloniaFact]
    public void A_dialog_has_it_before_it_shows()
    {
        var picture = Use(new FakePicture());
        var owner = new Window();
        owner.Show();
        var dialog = new Window();

        _ = dialog.ShowDialog(owner);

        Assert.Equal([owner, dialog], picture.Windows);
        Assert.All(picture.WereActive, Assert.False);
        owner.Close();
    }

    /// <summary>A system can make its window late.</summary>
    [AvaloniaFact]
    public void A_window_that_refuses_it_is_asked_again_once_it_is_open()
    {
        var picture = Use(new FakePicture { Failures = 1 });
        var window = new Window();

        window.Show();

        Assert.Equal([window, window], picture.Windows);
        window.Close();
    }

    /// <summary>Off at first.</summary>
    [AvaloniaFact]
    public void The_switch_counts_for_open_windows_and_new_ones()
    {
        Assert.False(MinimizedPicture.IsOn);
        var picture = Use(new FakePicture());
        var (open, later, closed) = (new Window(), new Window(), new Window());
        open.Show();
        closed.Show();
        closed.Close();

        MinimizedPicture.IsOn = true;
        later.Show();
        Assert.Equal([open, later], picture.On.OrderBy(each => picture.Windows.IndexOf(each)));
        MinimizedPicture.IsOn = false;

        Assert.Empty(picture.On);
        open.Close();
        later.Close();
    }

    [AvaloniaFact]
    public void Each_system_has_its_class()
    {
        Assert.IsType<MacMinimizedPicture>(Create(new MacTraits()));
        Assert.IsType<WindowsMinimizedPicture>(Create(new WindowsTraits()));
        Assert.Null(Create(new LinuxTraits()));

        static IMinimizedPicture? Create(OsTraits os) =>
            MinimizedPicture.Create(os, QPorticoApplication.OpenIcon, NullLogger.Instance);
    }

    /// <summary>The windows of this test belong to neither system, which is such a failure.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failure_is_logged_once_and_the_windows_open(bool isMac)
    {
        var log = new ListLog();
        OsTraits os = isMac ? new MacTraits() : new WindowsTraits();
        MinimizedPicture.Use(MinimizedPicture.Create(os, QPorticoApplication.OpenIcon, log), log);

        for (var i = 0; i < 2; i++)
        {
            var window = new Window();
            window.Show();
            Assert.True(window.IsVisible);
            window.Close();
        }

        Assert.Contains("minimized window", Assert.Single(log.Lines), StringComparison.Ordinal);
    }

    /// <summary>The program asks for the class of the running system.</summary>
    [AvaloniaFact]
    public void The_application_uses_the_class_of_its_system()
    {
        var log = new ListLog();
        using var keyboard = OsTraits.Current.SecureKeyboard.Start(_ => { });
        var application = new QPorticoApplication(() => new Window(), keyboard, log)
        {
            Os = new WindowsTraits(),
        };
        application.Initialize();

        application.OnFrameworkInitializationCompleted();

        var window = new Window();
        window.Show();
        Assert.Single(log.Lines);
        window.Close();
    }

    [Theory]
    [InlineData(_thumbnail, (200 << 16) | 120, 200, 120)]
    [InlineData(_thumbnail, 0xFFFF_FFFF, 1024, 1024)]
    [InlineData(_thumbnail, (1 << 16) | 0xFFFF, 1, 1024)]
    [InlineData(_thumbnail, 120, null, null)]
    [InlineData(_thumbnail, 200 << 16, null, null)]
    [InlineData(_thumbnail, 0, null, null)]
    [InlineData(_livePreview, 0, 1200, 9000)]
    public void The_size_is_bounded(uint message, long detail, int? width, int? height)
    {
        var size = WindowsMinimizedPicture.SizeOf(
            message,
            unchecked((nint)detail),
            new PixelSize(1200, 9000)
        );

        Assert.Equal(
            (width, height is { } limit ? Math.Min(limit, 4096) : null),
            (size?.Width, size?.Height)
        );
    }

    [Fact]
    public void A_window_without_a_size_gets_no_preview() =>
        Assert.Null(WindowsMinimizedPicture.SizeOf(_livePreview, 0, default));

    /// <summary>Every pixel is opaque, and the icon is in the middle where it fits.</summary>
    [AvaloniaTheory]
    [InlineData(1, 1, false)]
    [InlineData(20, 400, false)]
    [InlineData(27, 27, true)]
    [InlineData(200, 120, true)]
    [InlineData(1201, 767, true)]
    public void The_picture_is_the_icon_on_a_plain_ground(int width, int height, bool hasIcon)
    {
        var picture = new PlainPicture(new PixelSize(width, height), QPorticoApplication.OpenIcon);

        var rows = Enumerable.Range(0, height).Select(picture.Row).ToList();

        Assert.All(rows, row => Assert.Equal(width, row.Length));
        var pixels = rows.SelectMany(row => row).ToList();
        Assert.All(pixels, pixel => Assert.Equal(0xFF, (pixel >> 24) & 0xFF));
        var ground = pixels[0];
        Assert.Equal(hasIcon, pixels.Any(pixel => pixel != ground));
        // The edges show that it is not cut.
        Assert.All(rows[0].Concat(rows[^1]), pixel => Assert.Equal(ground, pixel));
        Assert.All(rows, row => Assert.Equal((ground, ground), (row[0], row[^1])));
    }

    [AvaloniaFact]
    public void Windows_makes_and_deletes_the_bitmaps()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has such bitmaps");
        Make();
        var before = GetGuiResources(GetCurrentProcess(), 0);

        for (var i = 0; i < 500; i++)
        {
            Make();
        }

        Assert.InRange(GetGuiResources(GetCurrentProcess(), 0), 0u, before + 50);

        static void Make()
        {
            using var bitmap = WindowsMinimizedPicture.CreateBitmap(
                new PixelSize(200, 120),
                QPorticoApplication.OpenIcon
            );
            Assert.False(bitmap.IsInvalid);
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetGuiResources(nint process, uint kind);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentProcess();

    private static FakePicture Use(FakePicture picture)
    {
        MinimizedPicture.Use(picture, NullLogger.Instance);
        return picture;
    }
}
