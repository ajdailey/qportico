using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Hosts;
using QPortico.Ui.Theme;

namespace QPortico.Ui.Tests.Theme;

/// <summary>Texts with and on the accent color of the desktop, which can be any color, in the real windows.</summary>
[Collection(nameof(WholeProgram))]
public sealed class AccentColorsTests : IDisposable
{
    private readonly WindowFixture _fixture = new(
        hosts: new HostList(
            [new("aaaaaaaaaaaaaaaa", "Databases")],
            [
                new("1111111111111111", "Main", "db.example") { GroupId = "aaaaaaaaaaaaaaaa" },
                new("2222222222222222", "Gate", "gate.example"),
            ]
        )
    );

    /// <summary>
    /// The orange of Ubuntu, yellow, dark blue, the usual blue, and the light blue of a high contrast theme of Windows,
    /// in both themes.
    /// </summary>
    public static TheoryData<string, bool> Accents =>
        new MatrixTheoryData<string, bool>(
            ["#E95420", "#FFD800", "#00006B", "#0078D7", "#8EE3F0", "#FFFFFF", "#000000"],
            [false, true]
        );

    public void Dispose()
    {
        _fixture.Dispose();
        AccentColors.Apply(
            Application.Current!,
            Application.Current!.PlatformSettings!.GetColorValues().AccentColor1
        );
    }

    [AvaloniaTheory]
    [MemberData(nameof(Accents))]
    public async Task Every_text_of_the_windows_can_be_read(string accent, bool isDark)
    {
        Apply(accent, isDark);
        await _fixture.Open();
        _fixture.Window.ShowWarningMarker(true);
        _fixture.Session.Ask(
            new QuestionForm("mock", UiText.ButtonConnect, UiText.ButtonCancel)
            {
                Fields = [new("_User:", false), new("_Password:", true)],
            },
            _ => { }
        );
        var texts = Check(_fixture.Window);
        Assert.Contains(Messages.Get(UiText.StatusWarnings), texts);
        Assert.Contains("mock", texts);

        _fixture.Choose(CommandId.About);
        await Wait.Until(() => _fixture.Window.OwnedWindows is [AboutDialog { IsVisible: true }]);
        var about = _fixture.Window.OwnedWindows[0];
        Assert.Contains(texts = Check(about), text =>
            text.StartsWith("https://", StringComparison.Ordinal)
        );
        about.Close();

        _fixture.Choose(CommandId.Preferences);
        await Wait.Until(() =>
            _fixture.Window.OwnedWindows is [PreferencesDialog { IsVisible: true }]
        );
        var dialog = _fixture.Window.OwnedWindows[0];
        var box = dialog.FindControl<ComboBox>("ThemeBox")!;
        Assert.Contains(
            Messages.Get(UiText.ButtonOk).Replace("_", "", StringComparison.Ordinal),
            Check(dialog)
        );
        box.IsDropDownOpen = true;
        dialog.UpdateLayout();
        var list = box.GetVisualDescendants().OfType<Popup>().Single().Child!;
        Assert.Contains(box.GetRealizedContainers(), item =>
            item is ComboBoxItem { IsSelected: true }
        );
        Assert.NotEmpty(Check(list));
        dialog.Close();
    }

    /// <summary>A saved host with its mark of an open session, and a group, in each state of a row.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Accents))]
    public async Task A_selected_row_can_be_read(string accent, bool isDark)
    {
        Apply(accent, isDark);
        var panel = (HostsPanel)_fixture.Window.Hosts;
        var list = panel.FindControl<ListBox>("List")!;
        var host = panel.FirstHost!;
        panel.Choose(host, HostAction.Connect);
        await _fixture.Ssh.NextConnection().Shell.Bounded();
        await Wait.Until(() => list.GetVisualDescendants().OfType<Ellipse>().Any());
        foreach (var index in new[] { 0, 1 })
        {
            list.SelectedIndex = index;
            _fixture.Window.UpdateLayout();
            var row = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(index));
            foreach (var state in new[] { "", ":focus", ":pointerover", ":pressed" })
            {
                if (state.Length > 0)
                {
                    ((IPseudoClasses)row.Classes).Set(state, true);
                }
                _fixture.Window.UpdateLayout();
                Assert.Equal(index == 0 ? 2 : 3, Check(row).Count);
                if (state.Length > 0)
                {
                    ((IPseudoClasses)row.Classes).Set(state, false);
                }
            }
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Accents))]
    public void What_the_mouse_changes_can_be_read(string accent, bool isDark)
    {
        Apply(accent, isDark);
        var (window, pane) = (Color("SystemRegionColor"), Color("SystemChromeMediumLowColor"));
        foreach (
            var key in new[]
            {
                "HyperlinkButtonForeground",
                "HyperlinkButtonForegroundPointerOver",
                "HyperlinkButtonForegroundPressed",
                "HyperlinkButtonForegroundVisited",
                "HyperlinkButtonForegroundVisitedPointerOver",
                "HyperlinkButtonForegroundVisitedPressed",
                "TextControlButtonForegroundPointerOver",
            }
        )
        {
            CanBeRead(key, Brush(key), window);
            CanBeRead(key, Brush(key), pane);
        }
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            var key = $"AccentButtonForeground{state}";
            CanBeRead(key, Brush(key), Brush($"AccentButtonBackground{state}"));
            key = $"CheckBoxCheckGlyphForegroundChecked{state}";
            CanBeRead(key, Brush(key), Brush($"CheckBoxCheckBackgroundFillChecked{state}"));
        }
        CanBeRead(
            "button in a field",
            Brush("TextControlButtonForegroundPressed"),
            Brush("TextControlButtonBackgroundPressed")
        );
        foreach (
            var key in new[]
            {
                "TextControlSelectionHighlightColor",
                "ComboBoxItemBackgroundSelectedPointerOver",
                "ComboBoxItemBackgroundSelectedPressed",
                "ComboBoxBackgroundUnfocused",
            }
        )
        {
            CanBeRead(key, Color("SystemBaseHighColor"), Brush(key));
        }
    }

    [AvaloniaFact]
    public void A_change_of_the_desktop_counts_at_once()
    {
        var settings = Application.Current!.PlatformSettings!;
        var before = settings.GetColorValues();
        var yellow = before with { AccentColor1 = Avalonia.Media.Color.Parse("#FFD800") };
        // What the class of each system calls.
        var change = typeof(DefaultPlatformSettings).GetMethod(
            "OnColorValuesChanged",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;

        change.Invoke(settings, [yellow]);

        Assert.Equal(yellow.AccentColor1, Brush("AccentButtonBackground"));
        Assert.Equal(Colors.Black, Brush("AccentButtonForeground"));
        change.Invoke(settings, [before]);
        Assert.NotEqual(yellow.AccentColor1, Brush("AccentButtonBackground"));
    }

    /// <summary>The user keeps the color of the desktop where it can be read.</summary>
    [AvaloniaFact]
    public void A_color_that_can_be_read_stays()
    {
        Apply("#00006B", isDark: false);
        Assert.Equal(Avalonia.Media.Color.Parse("#00006B"), Brush("HyperlinkButtonForeground"));
        Assert.Equal(Avalonia.Media.Color.Parse("#00006B"), Brush("AccentButtonBackground"));
        Assert.Equal(Colors.White, Brush("AccentButtonForeground"));

        // White has 4.4986 on it: black would be a surprise.
        Apply("#0078D7", isDark: false);
        Assert.Equal(Colors.White, Brush("AccentButtonForeground"));
        Assert.Equal(Colors.White, Brush("CheckBoxCheckGlyphForegroundChecked"));

        Apply("#FFD800", isDark: true);
        Assert.Equal(Avalonia.Media.Color.Parse("#FFD800"), Brush("HyperlinkButtonForeground"));
        Assert.Equal(Colors.Black, Brush("AccentButtonForeground"));
    }

    private static void Apply(string accent, bool isDark)
    {
        Application.Current!.RequestedThemeVariant = isDark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
        AccentColors.Apply(Application.Current, Avalonia.Media.Color.Parse(accent));
    }

    private static Color Color(string key) => (Color)Find(key);

    private static Color Brush(string key) => ((ISolidColorBrush)Find(key)).Color;

    private static object Find(string key)
    {
        var application = Application.Current!;
        Assert.True(application.TryGetResource(key, application.ActualThemeVariant, out var value));
        return value!;
    }

    /// <summary>Compares every text that shows with what is behind it, and returns the texts.</summary>
    private static List<string> Check(Visual root)
    {
        (root as Window)?.UpdateLayout();
        var texts = new List<string>();
        foreach (var each in root.GetVisualDescendants().OfType<Control>().Prepend((Control)root))
        {
            if (!each.IsEffectivelyVisible || !each.IsEffectivelyEnabled || each.Bounds.Width == 0)
            {
                continue;
            }
            var (text, color) = each switch
            {
                TextBlock { Text.Length: > 0 } block => (block.Text, block.Foreground),
                TextPresenter { Text.Length: > 0 } box => (box.Text, box.Foreground),
                Ellipse mark => ("", mark.Fill),
                _ => ("", null),
            };
            if (color is ISolidColorBrush brush)
            {
                var ground = Behind(each);
                CanBeRead(text, Over(brush, ground, each.Opacity), ground);
                if (text.Length > 0)
                {
                    texts.Add(text);
                }
            }
        }
        return texts;
    }

    private static Color Behind(Visual control)
    {
        var ground = Color("SystemRegionColor");
        foreach (var each in control.GetVisualAncestors().Reverse().Append(control))
        {
            var brush = each switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                ContentPresenter presenter => presenter.Background,
                TextBlock block => block.Background,
                _ => null,
            };
            if (brush is ISolidColorBrush solid)
            {
                ground = Over(solid, ground);
            }
        }
        return ground;
    }

    /// <summary>What shows of a brush, with the opacity of its color too.</summary>
    private static Color Over(ISolidColorBrush brush, Color ground, double opacity = 1)
    {
        var color = Contrast.Over(
            Solid(brush.Color),
            Solid(ground),
            opacity * brush.Opacity * brush.Color.A / 255
        );
        return Avalonia.Media.Color.FromRgb(color.R, color.G, color.B);
    }

    private static Rgb Solid(Color color) => new((color.R << 16) | (color.G << 8) | color.B);

    private static void CanBeRead(string what, Color text, Color ground)
    {
        var contrast = Contrast.Between(Solid(text), Solid(ground));
        Assert.True(
            contrast >= Contrast.Text,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{what}: {text} on {ground} has {contrast:F2}"
            )
        );
    }
}
