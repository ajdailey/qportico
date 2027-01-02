using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using QPortico.App.Theme;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Theme;

/// <summary>
/// Makes links, and texts on the accent color of the desktop, readable: the desktop can have any color, and the
/// theme of the toolkit takes it as it is. What the theme does with it is replaced here, in one place, by the
/// names of its resources.
/// </summary>
internal static class AccentColors
{
    private static readonly Rgb _white = new(0xffffff);
    private static readonly Rgb _black = new(0);

    /// <summary>What shows the accent color on the background of a window or a field.</summary>
    private static readonly string[] _texts =
    [
        "HyperlinkButtonForeground",
        "HyperlinkButtonForegroundPointerOver",
        "HyperlinkButtonForegroundPressed",
        "HyperlinkButtonForegroundVisited",
        "HyperlinkButtonForegroundVisitedPointerOver",
        "HyperlinkButtonForegroundVisitedPressed",
        "TextControlButtonForegroundPointerOver",
        "TextControlBorderBrushFocused",
        "TabItemHeaderSelectedPipeFill",
    ];

    /// <summary>
    /// White stays on an accent color that is nearly dark enough, as the usual blue of Windows, and the color gets
    /// a little darker.
    /// </summary>
    private const double _nearly = 4;

    /// <summary>What has the accent color as its background: text, background, and the step from the color.</summary>
    private static readonly (string Text, string Ground, int Step)[] _onAccent =
    [
        ("AccentButtonForeground", "AccentButtonBackground", 0),
        ("AccentButtonForegroundPointerOver", "AccentButtonBackgroundPointerOver", 1),
        ("AccentButtonForegroundPressed", "AccentButtonBackgroundPressed", 2),
        ("TextControlButtonForegroundPressed", "TextControlButtonBackgroundPressed", 0),
        ("CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckBackgroundFillChecked", 0),
        (
            "CheckBoxCheckGlyphForegroundCheckedPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPointerOver",
            1
        ),
        (
            "CheckBoxCheckGlyphForegroundCheckedPressed",
            "CheckBoxCheckBackgroundFillCheckedPressed",
            2
        ),
    ];

    private const string _low = "SystemControlHighlightListAccentLowBrush";
    private const string _medium = "SystemControlHighlightListAccentMediumBrush";
    private const string _high = "SystemControlHighlightListAccentHighBrush";

    /// <summary>Backgrounds with texts that have the colors of any other text, and the brush of the theme for them.</summary>
    private static readonly (string Ground, string Brush)[] _grounds =
    [
        ("TextControlSelectionHighlightColor", "SystemControlHighlightAccentBrush"),
        // The selected row of a list.
        (_low, _low),
        (_medium, _medium),
        (_high, _high),
        ("ComboBoxItemBackgroundSelected", _low),
        ("ComboBoxItemBackgroundSelectedPointerOver", _medium),
        ("ComboBoxItemBackgroundSelectedPressed", _high),
        ("ComboBoxBackgroundUnfocused", _low),
    ];

    /// <summary>Follows the accent color of the desktop from now on.</summary>
    /// <param name="application">The application, once its theme is loaded.</param>
    internal static void Follow(Application application)
    {
        if (application.PlatformSettings is { } settings)
        {
            settings.ColorValuesChanged += (_, colors) => Apply(application, colors.AccentColor1);
            Apply(application, settings.GetColorValues().AccentColor1);
        }
    }

    /// <summary>Takes an accent color into both themes.</summary>
    /// <param name="application">The application.</param>
    /// <param name="accent">The color.</param>
    internal static void Apply(Application application, Color accent)
    {
        // Without the opacity.
        accent = Paint(Solid(accent));
        var theme = application.Styles.OfType<FluentTheme>().Single();
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            // Here the shades come from the same color as the texts on them.
            theme.Palettes[variant] = new ColorPaletteResources { Accent = accent };
            // Of the theme itself: the application has the replaced brushes, which are opaque.
            application.Resources.ThemeDictionaries[variant] = Create(Find<Color>, key =>
                Find<ISolidColorBrush>(key).Opacity
            );

            T Find<T>(string key) =>
                theme.TryGetResource(key, variant, out var value) && value is T found
                    ? found
                    : throw new InvalidOperationException($"The theme has no {key}");
        }
    }

    private static ResourceDictionary Create(
        Func<string, Color> color,
        Func<string, double> opacity
    )
    {
        var accent = Solid(color("SystemAccentColor"));
        var window = Solid(color("SystemRegionColor"));
        var pane = Solid(color("SystemChromeMediumLowColor"));
        var high = color("SystemBaseHighColor");
        var brushes = new ResourceDictionary();
        var text = Contrast.Readable(accent, window, pane);
        foreach (var key in _texts)
        {
            brushes[key] = Brush(text);
        }
        var isWhite = Contrast.Between(_white, accent) >= _nearly;
        // Away from the text, so that a step under the mouse makes it clearer and not worse.
        var (on, end, shades) = isWhite ? (_white, _black, "Dark") : (_black, _white, "Light");
        foreach (var (key, ground, step) in _onAccent)
        {
            var shade = step == 0 ? accent : Solid(color($"SystemAccentColor{shades}{step}"));
            brushes[key] = Brush(on);
            brushes[ground] = Brush(Contrast.Ground(shade, end, (on, 1)));
        }
        foreach (var (key, brush) in _grounds)
        {
            var ground = Contrast.Over(accent, pane, opacity(brush));
            brushes[key] = Brush(Contrast.Ground(ground, window, (Solid(high), high.A / 255.0)));
        }
        return brushes;
    }

    private static Rgb Solid(Color color) => new((color.R << 16) | (color.G << 8) | color.B);

    private static Color Paint(Rgb color) => Color.FromRgb(color.R, color.G, color.B);

    private static SolidColorBrush Brush(Rgb color) => new(Paint(color));
}
