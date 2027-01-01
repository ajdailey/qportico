using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using QPortico.App.I18n;
using QPortico.Core.Terminal;
using QPortico.Ssh.Tests.OpenSsh;
using QPortico.Ui.Tests;

namespace QPortico.Launcher.Tests.Acceptance;

/// <summary>What a user does in a session, with real programs on a real host.</summary>
public sealed class RealSessionTests
{
    [AvaloniaFact]
    public async Task A_first_login_shows_the_banner_asks_and_remembers_the_host()
    {
        await using var real = await RealWindow.StartAsync();
        real.Open();
        await real.ShowsAsync("SHA256:");
        Assert.False(File.Exists(real.KnownHosts));
        await real.AnswerAsync(UiText.ButtonTrust);
        await real.ShowsAsync("Sample notice");
        await real.UnlockAsync("wrong");
        await real.ShowsAsync(Messages.Get(UiText.AskPassphraseAgain));
        await real.UnlockAsync(OpenSshHost.Passphrase);
        await real.PromptAsync();

        Assert.StartsWith(
            real.HostName,
            await File.ReadAllTextAsync(real.KnownHosts, TestContext.Current.CancellationToken),
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Sample notice", real.Text, StringComparison.Ordinal);
        await real.ShowsAsync("Sample notice");
    }

    /// <summary>A hidden name has to be found again, or every login would ask.</summary>
    [AvaloniaFact]
    public async Task The_configuration_file_names_the_host_and_its_command()
    {
        await using var real = await RealWindow.StartAsync();
        await real.OpenAsync(
            "alias",
            "HashKnownHosts yes",
            "RemoteCommand echo mock command; exit 3"
        );
        await real.AnswerAsync(UiText.ButtonTrust);
        await real.UnlockAsync(OpenSshHost.Passphrase);
        await real.ShowsAsync("mock command");
        await real.ButtonAsync(UiText.ButtonConnectAgain);

        Assert.StartsWith(
            "|1|",
            await File.ReadAllTextAsync(real.KnownHosts, TestContext.Current.CancellationToken),
            StringComparison.Ordinal
        );
        real.Press(PhysicalKey.Enter);
        await real.UnlockAsync(OpenSshHost.Passphrase);
        await real.ButtonAsync(UiText.ButtonConnectAgain);
    }

    [AvaloniaFact]
    public async Task A_tunnel_of_the_configuration_file_is_listed()
    {
        await using var real = await RealWindow.StartAsync();
        await real.OpenAsync("alias", "RemoteForward 0 127.0.0.1:1");
        await real.AnswerAsync(UiText.ButtonTrust);
        await real.UnlockAsync(OpenSshHost.Passphrase);

        await real.ShowsAsync("on the host, to 127.0.0.1:1 from this computer");
        await real.PromptAsync();
    }

    [AvaloniaFact]
    public async Task A_changed_host_key_stops_the_connection_and_changes_nothing()
    {
        await using var real = await RealWindow.StartAsync();
        var other = Path.Combine(real.Remote, "other");
        await Tool.GenerateKeyAsync(other, "");
        var token = TestContext.Current.CancellationToken;
        var line = $"{real.HostName} {await File.ReadAllTextAsync(other + ".pub", token)}";
        await File.WriteAllTextAsync(real.KnownHosts, line, token);

        real.Open();

        await real.ButtonAsync(UiText.ButtonConnectAgain);
        await real.ShowsAsync("SHA256:");
        Assert.Equal(line, await File.ReadAllTextAsync(real.KnownHosts, token));
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("\\033[?1049h\\033[5;5Hs\\145cond")]
    public async Task Enter_connects_again_and_keeps_the_text_of_the_last_session(string left)
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        await real.LineAsync("echo kept; echo line");
        await real.PromptAsync();
        await real.LineAsync($"printf '{left}'; exit 3");
        await real.ButtonAsync(UiText.ButtonConnectAgain);

        real.Press(PhysicalKey.Enter);
        await real.UnlockAsync(OpenSshHost.Passphrase);
        await real.UntilAsync(() => LastPrompt(real) > LastText(real, "exit 3"), "a new prompt");

        Assert.Contains("kept", Rows(real));
        Assert.Contains("line", Rows(real));
        Assert.DoesNotContain("second", real.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_host_follows_the_size_of_the_window()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        var before = real.Terminal.Cells!.Value;

        real.Window.Width -= 200;
        real.Window.Height -= 100;
        await real.UntilAsync(() => real.Terminal.Cells != before, "a smaller terminal");
        var size = real.Terminal.Cells!.Value;
        // The host gets the size once no other followed; the screen shows it first.
        await real.UntilAsync(() => real.Frame!.Size == size, "a smaller screen");

        await real.LineAsync("stty size");
        await real.ShowsAsync($"{size.Rows} {size.Columns}");
    }

    [AvaloniaFact]
    public async Task Colors_styles_and_line_drawing_reach_the_screen()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();

        await real.LineAsync(
            @"clear; printf '\033[31mR\033[0;1;4mB\033[0m\033[38;2;1;2;3mT\033[0m\033(0lqk\033(B\342\224\202\346\226\207e\314\201\n'"
        );
        await real.PromptAsync();

        var row = real.Frame!.Row(0);
        Assert.Equal("RBT\u250c\u2500\u2510\u2502\u6587e\u0301", Rows(real)[0]);
        Assert.NotEqual(real.Frame.Foreground, row[0].Foreground);
        Assert.Equal(TerminalStyle.Bold | TerminalStyle.Underline, row[1].Style);
        Assert.Equal(new Rgb(0x010203), row[2].Foreground);
        Assert.Equal(2, row[7].Width);
    }

    [AvaloniaFact]
    public async Task Less_uses_the_second_screen_and_leaves_the_first_as_it_was()
    {
        await using var real = await RealWindow.StartAsync();
        Assert.SkipWhen(Tool.Find("less") is null, "less is not installed.");
        await File.WriteAllLinesAsync(
            Path.Combine(real.Remote, "text"),
            Enumerable.Range(1, 500).Select(number => $"number {number}"),
            TestContext.Current.CancellationToken
        );
        await real.LogInAsync();
        await real.LineAsync("echo before; less text");
        await real.UntilAsync(() => Rows(real)[0] == "number 1", "the first line of the file");

        real.Press(PhysicalKey.PageDown);
        await real.UntilAsync(() => !Rows(real).Contains("number 1"), "the next page");
        real.Window.KeyTextInput("G");
        await real.ShowsAsync("number 500");
        real.Window.KeyTextInput("q");

        await real.PromptAsync();
        Assert.Contains("before", Rows(real));
        Assert.DoesNotContain("number", real.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_program_that_asks_gets_the_mouse()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        await real.LineAsync(@"printf '\033[?1000h\033[?1006hasked\n'; cat > /dev/null");
        await real.UntilAsync(
            () => real.Frame!.Modes.HasFlag(TerminalModes.Mouse) && Rows(real).Contains("asked"),
            "a program with the mouse"
        );

        real.Window.Click(Place(real, 4, 7), count: 1);

        // The terminal driver of the host shows what cat reads.
        await real.ShowsAsync("[<0;5;8M");
        await real.ShowsAsync("[<0;5;8m");
    }

    /// <summary>The shortcut between the two keys stays with the window.</summary>
    [AvaloniaFact]
    public async Task Shift_Enter_is_a_key_of_its_own_for_a_program_that_asks()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        await real.LineAsync(@"printf '\033[>1uasked\n'; cat > /dev/null");
        await real.UntilAsync(() => Rows(real).Contains("asked"), "a program that asks");

        real.Press(PhysicalKey.Enter, RawInputModifiers.Shift);
        Shortcut(real, PhysicalKey.A);
        await real.UntilAsync(() => real.Frame!.HasSelection, "a selection");
        real.Press(PhysicalKey.Enter, RawInputModifiers.Shift);

        // The terminal driver of the host shows what cat reads.
        await real.ShowsAsync("^[[13;2u^[[13;2u");
    }

    [AvaloniaFact]
    public async Task Several_lines_are_confirmed_and_arrive_and_a_selection_is_copied()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        await real.LineAsync("clear; cat > pasted");
        await real.UntilAsync(
            () => !real.Frame!.Modes.HasFlag(TerminalModes.BracketedPaste) && Rows(real)[0] == "",
            "cat"
        );
        await real.Window.Clipboard!.SetTextAsync("first word\nsecond\n");

        Shortcut(real, PhysicalKey.V);
        await real.AnswerAsync(UiText.ButtonPaste);
        await real.UntilAsync(() => Rows(real).Contains("second"), "the pasted text");
        real.Press(PhysicalKey.D, RawInputModifiers.Control);
        await real.PromptAsync();
        Assert.Equal(
            "first word\nsecond\n",
            await File.ReadAllTextAsync(
                Path.Combine(real.Remote, "pasted"),
                TestContext.Current.CancellationToken
            )
        );

        var row = Rows(real).IndexOf("first word");
        real.Window.Click(Place(real, 7, row), count: 2);
        await real.UntilAsync(() => real.Frame!.HasSelection, "a selection");
        Shortcut(real, PhysicalKey.C);
        await Wait.Until(async () => await real.Window.Clipboard!.TryGetTextAsync() == "word");
    }

    [AvaloniaFact]
    public async Task Ctrl_C_ends_a_flood()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();
        await real.LineAsync("yes flood");
        await real.UntilAsync(() => Rows(real).All(row => row is "flood" or ""), "a flood");

        real.Press(PhysicalKey.C, RawInputModifiers.Control);

        await real.PromptAsync();
        await real.LineAsync("echo $((40 + 2))");
        await real.UntilAsync(() => Rows(real).Contains("42"), "an answer");
    }

    [AvaloniaFact]
    public async Task A_marked_update_shows_as_a_whole()
    {
        await using var real = await RealWindow.StartAsync();
        await real.LogInAsync();

        // The program ends inside the update; it shows once the time for one is over.
        await real.LineAsync(
            @"clear; printf '\033[?2026hopen\n'; read answer; printf '\033[?2026l'"
        );
        await real.UntilAsync(() => Rows(real).Contains("open"), "the unfinished update");
        real.Press(PhysicalKey.Enter);

        await real.PromptAsync();
    }

    private static List<string> Rows(RealWindow real) =>
        [.. real.Text.Split('\n').Select(row => row.TrimEnd())];

    private static int LastPrompt(RealWindow real) =>
        Rows(real).FindLastIndex(row => row == "ready>");

    private static int LastText(RealWindow real, string text) =>
        Rows(real).FindLastIndex(row => row.Contains(text, StringComparison.Ordinal));

    private static void Shortcut(RealWindow real, PhysicalKey key) =>
        real.Press(
            key,
            Core.Util.Os.OsTraits.Current.HasCommandKey
                ? RawInputModifiers.Meta
                : RawInputModifiers.Control | RawInputModifiers.Shift
        );

    /// <summary>The middle of a cell in the window.</summary>
    private static Point Place(RealWindow real, int column, int row)
    {
        var font = real.Terminal.Font!;
        return real
            .Terminal.TranslatePoint(
                real.Terminal.Origin
                    + new Point((column + 0.5) * font.Width, (row + 0.5) * font.Height),
                real.Window
            )!
            .Value;
    }
}
