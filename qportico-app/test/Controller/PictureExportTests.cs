using System.Globalization;
using System.Text.RegularExpressions;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.IO;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>Copy Picture and Save Picture As, from the command to the file; the test is the UI thread.</summary>
public sealed class PictureExportTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly Services _services;
    private readonly FakeMainView _view = new();
    private readonly ManualClock _clock = new();
    private readonly MainController _controller;

    public PictureExportTests()
        : this(null) { }

    private PictureExportTests(OsTraits? os)
    {
        _services = new Services(os);
        _controller = new MainController(_view, _services.App, _clock);
    }

    private string Target => _folder.File("a.png");

    private string? Notice => _view.Notice;

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task The_commands_are_enabled_while_the_selected_tab_shows_a_picture()
    {
        await Open();
        Assert.False(IsEnabled);

        var (shell, emulator) = await Open(new FakePicture(1, 1, CellPixels.Standard));
        Assert.True(IsEnabled);
        _view.Select(_view.Sessions[0]);
        Assert.False(IsEnabled);
        _view.Select(_view.Sessions[1]);
        // A hidden tab gives its pictures back, so they return with a later frame.
        _services.Ui.RunUntil(() => IsEnabled);

        emulator.Pictures = [new PicturePlace(null, 0, 0, 1, 1, 0, 0)];
        shell.Send("y");
        _services.Ui.RunUntil(() => !IsEnabled);
        _view.Choose(CommandId.SavePicture);
        _view.Choose(CommandId.CopyPicture);
        Assert.Null(_view.PictureFile);
        Assert.Empty(_view.Prepared);
    }

    /// <summary>The host replaces the picture while the dialog is open.</summary>
    [Fact]
    public async Task The_picture_of_the_moment_of_the_command_is_saved_on_a_worker_with_a_busy_cursor()
    {
        var threads = new List<int>();
        var chosen = new FakePicture(3, 2, CellPixels.Standard, Color)
        {
            Copying = () => threads.Add(Environment.CurrentManagedThreadId),
        };
        var (shell, emulator) = await Open(chosen);
        File.WriteAllText(Target, "old");

        _view.Choose(CommandId.SavePicture);
        emulator.Pictures =
        [
            new PicturePlace(new FakePicture(1, 1, CellPixels.Standard), 0, 0, 1, 1, 0, 0),
        ];
        shell.Send("y");
        _services.Ui.RunUntil(() => _view.Sessions[0].Screen == "xy");
        Assert.Empty(_view.Busy);
        _view.PictureFile!.Value.Chosen(Target);
        Assert.Equal([true], _view.Busy);
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);

        Assert.Equal(Png(chosen), File.ReadAllBytes(Target));
        Assert.Equal([Target], Directory.GetFiles(_folder.Path));
        Assert.Equal(Messages.Format(UiText.NoticePictureSaved, Target), Notice);
        Assert.NotEqual(Environment.CurrentManagedThreadId, threads[0]);
        Assert.Null(_view.Sessions[0].Message);
    }

    /// <summary>A picture belongs to the user's folder, the settings to the program.</summary>
    [Fact]
    public async Task On_Unix_others_may_read_a_picture_as_any_new_file_there_but_not_the_settings()
    {
        Assert.SkipWhen(Path.DirectorySeparatorChar == '\\', "Windows uses access lists");
        await Open(new FakePicture(1, 1, CellPixels.Standard));
        Assert.True(await _services.App.Settings.UpdateAsync(now => now with { Pictures = false }));
        var other = _folder.File("other");
        File.WriteAllText(other, "");

        Save();
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);

#pragma warning disable CA1416 // Skipped on Windows above.
        Assert.Equal(File.GetUnixFileMode(other), File.GetUnixFileMode(Target));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(Path.Combine(_services.Settings, SettingsStore.FileName))
        );
#pragma warning restore CA1416
    }

    /// <summary>The Buddhist calendar would give another year, and some cultures other digits.</summary>
    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public async Task The_suggested_name_is_ours_with_date_and_time(string culture)
    {
        var (shell, _) = await Open(new FakePicture(1, 1, CellPixels.Standard));
        shell.Send("title:../host name;");
        _services.Ui.RunUntil(() =>
            _view.Sessions[0].Title.Contains("host name", StringComparison.Ordinal)
        );
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            _view.Choose(CommandId.SavePicture);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        var name = _view.PictureFile!.Value.Name;
        Assert.Matches(
            new Regex(
                @"^picture-2[0-9]{3}-[01][0-9]-[0-3][0-9]-[0-2][0-9][0-5][0-9][0-5][0-9]\.png$"
            ),
            name
        );
        Assert.InRange(int.Parse(name[8..12], CultureInfo.InvariantCulture), 2025, 2200);
        Assert.True(new WindowsTraits().IsFileName(name));
    }

    public static TheoryData<Type, UiText> Failures =>
        new()
        {
            { typeof(IOException), UiText.NoticePictureFailed },
            { typeof(UnauthorizedAccessException), UiText.NoticePictureNotAllowed },
            { typeof(DirectoryNotFoundException), UiText.NoticePictureNoFolder },
            { typeof(OutOfMemoryException), UiText.NoticePictureFailed },
        };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failure_keeps_the_old_file_tells_why_and_lets_the_next_command_run(
        Type failure,
        UiText text
    )
    {
        var fails = true;
        var picture = new FakePicture(1, 1, CellPixels.Standard)
        {
            Copying = () =>
            {
                if (fails)
                {
                    throw (Exception)Activator.CreateInstance(failure, "mock reason")!;
                }
            },
        };
        await Open(picture);
        File.WriteAllText(Target, "old");

        Save();
        _services.Ui.RunUntil(() => Notice == Messages.Get(text));

        Assert.Equal("old", File.ReadAllText(Target));
        Assert.Equal([Target], Directory.GetFiles(_folder.Path));
        // The message can have the path.
        var line = Assert.Single(_services.App.Recent.Snapshot());
        Assert.Contains(failure.FullName!, line, StringComparison.Ordinal);
        Assert.DoesNotContain("mock reason", line, StringComparison.Ordinal);
        fails = false;
        Save();
        _services.Ui.RunUntil(() => Notice == Messages.Format(UiText.NoticePictureSaved, Target));
        Assert.Equal(Png(picture), File.ReadAllBytes(Target));
    }

    [Fact]
    public async Task A_full_drive_keeps_the_old_file_and_says_so()
    {
        Assert.SkipUnless(File.Exists("/dev/full"), "Only Linux has this device");
        using var full = new PictureExportTests(new FullDrive());
        await full.Open(new FakePicture(100, 100, CellPixels.Standard));
        File.WriteAllText(full.Target, "old");

        full.Save();
        full._services.Ui.RunUntil(() => full._view.Busy.Count == 2);

        Assert.Equal(Messages.Get(UiText.NoticePictureDriveFull), full.Notice);
        Assert.Equal("old", File.ReadAllText(full.Target));
        Assert.Equal([full.Target], Directory.GetFiles(full._folder.Path));
    }

    [Theory]
    [InlineData("relative.png")]
    [InlineData("")]
    public async Task An_answer_that_is_no_full_path_writes_nothing(string path)
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));

        Save(path);
        _services.Ui.RunUntil(() => Notice == Messages.Get(UiText.NoticePictureFailed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_dialog_without_an_answer_leaves_the_commands_usable(bool fails)
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));
        _view.Choose(CommandId.SavePicture);
        _view.Choose(CommandId.CopyPicture);
        Assert.Equal(Messages.Get(UiText.NoticePictureBusy), Notice);
        _view.ShowNotice("");

        if (fails)
        {
            _view.PictureFile!.Value.Failed();
            Assert.Equal(Messages.Get(UiText.NoticePictureFailed), Notice);
        }
        else
        {
            _view.PictureFile!.Value.Chosen(null);
            Assert.Equal("", Notice);
        }

        Assert.Empty(_view.Busy);
        _view.Choose(CommandId.CopyPicture);
        _services.Ui.RunUntil(() => _view.CopiedPicture is not null);
    }

    [Fact]
    public async Task A_file_chosen_after_the_tab_closed_is_not_written_and_that_is_told()
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));
        _view.Choose(CommandId.SavePicture);
        _view.Choose(CommandId.CloseTab);

        _view.PictureFile!.Value.Chosen(Target);

        Assert.Equal(Messages.Get(UiText.NoticePictureNotSaved), Notice);
        Assert.Empty(_view.Busy);
        Assert.False(File.Exists(Target));
    }

    /// <summary>The worker waits in the middle of the work; what it did until then must go.</summary>
    [Theory]
    [InlineData("button")]
    [InlineData("tab")]
    [InlineData("window")]
    public async Task A_cancel_keeps_the_old_file_and_gives_everything_back(string how)
    {
        using var reached = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        var picture = new FakePicture(1, 1, CellPixels.Standard)
        {
            Copying = () =>
            {
                reached.Set();
                Assert.True(goOn.Wait(TestSettings.Bound));
            },
        };
        await Open(picture);
        var tab = _view.Sessions[0];
        File.WriteAllText(Target, "old");

        Save();
        Assert.True(reached.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));
        Assert.Equal(2, Directory.GetFiles(_folder.Path).Length);
        // The wait of the notice is the only timer.
        await Wait.Until(() => _clock.Waiting == 1);
        Assert.Null(tab.Message);
        _clock.Advance(PictureExport.Delay);
        _services.Ui.RunUntil(() => tab.Message is not null);
        Assert.Equal(Messages.Get(UiText.PictureSaving), tab.Message!.Text);
        Assert.Equal([MessageAction.CancelPicture], tab.Message.Actions);
        switch (how)
        {
            case "button":
                tab.Input.Choose(MessageAction.CancelPicture);
                break;
            case "tab":
                _view.Choose(CommandId.CloseTab);
                break;
            default:
                _view.CloseNow();
                break;
        }
        goOn.Set();
        await Wait.Until(() => Directory.GetFiles(_folder.Path).Length == 1);

        Assert.Equal("old", File.ReadAllText(Target));
        if (how == "window")
        {
            Assert.Null(Notice);
            return;
        }
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);
        Assert.Equal(Messages.Get(UiText.NoticePictureNotSaved), Notice);
        if (how == "button")
        {
            Assert.Null(tab.Message);
        }
    }

    [Fact]
    public async Task Work_that_ends_soon_shows_no_message_and_leaves_no_timer()
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));

        Save();
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);

        await Wait.Until(() => _clock.Waiting == 0);
        _clock.Advance(PictureExport.Delay);
        Assert.Null(_view.Sessions[0].Message);
    }

    [Fact]
    public async Task The_picture_goes_to_the_clipboard_as_the_worker_made_it_ready()
    {
        var picture = new FakePicture(1, 1, CellPixels.Standard);
        await Open(picture);

        _view.Choose(CommandId.CopyPicture);
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);

        Assert.Same(picture, _view.CopiedPicture!.Picture);
        Assert.False(_view.CopiedPicture.IsDisposed);
        Assert.Null(Notice);
    }

    [Theory]
    [InlineData("clipboard")]
    [InlineData("work")]
    public async Task A_copy_that_fails_is_told(string what)
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));
        _view.CannotCopy = what == "clipboard";
        _view.Preparing = _ => throw new InvalidOperationException("mock reason");
        if (what == "clipboard")
        {
            _view.Preparing = null;
        }

        _view.Choose(CommandId.CopyPicture);
        _services.Ui.RunUntil(() => _view.Busy.Count == 2);

        Assert.Equal(Messages.Get(UiText.NoticeNotCopied), Notice);
        Assert.Null(_view.CopiedPicture);
    }

    /// <summary>The picture is ready when the cancel comes, so its native memory must be given back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_canceled_at_the_last_moment_is_given_back(bool closesWindow)
    {
        await Open(new FakePicture(1, 1, CellPixels.Standard));
        var tab = _view.Sessions[0];

        _view.Choose(CommandId.CopyPicture);
        await Wait.Until(() => !_view.Prepared.IsEmpty);
        if (closesWindow)
        {
            _view.CloseNow();
        }
        else
        {
            tab.Input.Choose(MessageAction.CancelPicture);
        }
        _services.Ui.RunUntil(() => _view.Prepared.Single().IsDisposed);

        Assert.Null(_view.CopiedPicture);
        Assert.Equal(closesWindow ? null : Messages.Get(UiText.NoticePictureNotCopied), Notice);
    }

    private bool IsEnabled
    {
        get
        {
            Assert.Equal(
                _view.Enabled[CommandId.CopyPicture],
                _view.Enabled[CommandId.SavePicture]
            );
            return _view.Enabled[CommandId.CopyPicture];
        }
    }

    private static uint Color(int x, int y) => x == 1 ? 0 : 0xFF000000 | (uint)((x << 16) + y + 7);

    private static byte[] Png(TerminalPicture picture)
    {
        using var stream = new MemoryStream();
        PngWriter.Write(picture, stream, CancellationToken.None);
        return stream.ToArray();
    }

    private void Save(string? path = null)
    {
        _view.Choose(CommandId.SavePicture);
        _view.PictureFile!.Value.Chosen(path ?? Target);
    }

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Open(FakePicture? picture = null)
    {
        _controller.Open(new("river", null, 22));
        var tab = _view.Sessions[^1];
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => tab.Message is null);
        var emulator = _services.Terminals.Next();
        if (picture is not null)
        {
            emulator.Pictures = [new PicturePlace(picture, 0, 0, 1, 1, 0, 0)];
        }
        shell.Send("x");
        _services.Ui.RunUntil(() => tab.Screen == "x");
        return (shell, emulator);
    }

    /// <summary>A drive that takes no byte: each new file is the device that is always full.</summary>
    private sealed class FullDrive : UnixTraits
    {
        public override IReadOnlyList<string> TerminalFonts => Current.TerminalFonts;

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override FileStream CreateWithFolderAccess(string path, string replaced) =>
            new("/dev/full", FileMode.Open, FileAccess.Write);
    }
}
