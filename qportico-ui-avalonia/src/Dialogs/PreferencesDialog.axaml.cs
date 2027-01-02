using Avalonia.Automation;
using Avalonia.Controls;
using QPortico.App.Config;
using QPortico.App.I18n;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Dialogs;

/// <summary>The settings of the program.</summary>
internal sealed partial class PreferencesDialog : Window, IPreferencesView
{
    private static readonly int[] _sizes =
    [
        0,
        8,
        9,
        10,
        11,
        12,
        13,
        14,
        16,
        18,
        20,
        24,
        28,
        36,
        48,
        72,
    ];
    private static readonly int[] _connections = [8, 16, 32, 64, 128, 256, 512, 1024];
    private static readonly int[] _seconds = [5, 10, 15, 30, 60, 120, 300];

    private readonly Preferences _current;
    private readonly Func<ThemeMode> _theme;
    private readonly Func<string> _scheme;
    private readonly FontBoxList _fonts;
    private readonly Func<int> _size;
    private readonly Func<int> _most;
    private readonly Func<int> _socks;

    /// <summary>Creates the dialog with the defaults, for the designer.</summary>
    public PreferencesDialog()
        : this(Preferences.Of(new Settings()), OsTraits.Current, _ => null, isFontRefused: false)
    { }

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="current">What it shows first. A number of the settings file beside the usual ones stays.</param>
    /// <param name="os">The platform's values.</param>
    /// <param name="submit">Takes the choice after OK; returns the error, or null to close.</param>
    /// <param name="isFontRefused">True when the chosen font cannot be used.</param>
    internal PreferencesDialog(
        Preferences current,
        OsTraits os,
        Func<Preferences, string?> submit,
        bool isFontRefused
    )
    {
        InitializeComponent();
        _current = current;
        Title = Messages.Get(UiText.PreferencesTitle);
        _theme = Fill(ThemeBox, Enum.GetValues<ThemeMode>(), current.Theme, mode =>
            Label(
                mode switch
                {
                    ThemeMode.Light => UiText.CommandThemeLight,
                    ThemeMode.Dark => UiText.CommandThemeDark,
                    _ => UiText.CommandThemeSystem,
                }
            )
        );
        _scheme = Fill(
            ColorsBox,
            [ColorSchemes.FollowTheme, .. ColorSchemes.All.Select(scheme => scheme.Id)],
            current.Colors,
            id =>
                Label(
                    ColorSchemes.All.FirstOrDefault(scheme => scheme.Id == id)?.Name
                        ?? UiText.ColorsFollowTheme
                )
        );
        _size = Fill(SizeBox, With(_sizes, current.FontSize), current.FontSize, points =>
            points == 0
                ? Messages.Format(UiText.PreferencesDefaultSize, os.TerminalFontPoints)
                : Messages.Format(UiText.PreferencesPoints, points)
        );
        var tunnel = current.Tunnel;
        _most = Fill(
            ConnectionsBox,
            With(_connections, tunnel.Connections),
            tunnel.Connections,
            number => Messages.Format(UiText.PreferencesNumber, number)
        );
        _socks = Fill(SocksBox, With(_seconds, tunnel.SocksSeconds), tunnel.SocksSeconds, number =>
            Messages.Format(UiText.PreferencesSeconds, number)
        );
        _fonts = new FontBoxList(FontBox, current.FontFamily, isFontRefused);
        Connect(ThemeLabel, ThemeBox, UiText.PreferencesTheme);
        Connect(ColorsLabel, ColorsBox, UiText.PreferencesColors);
        Connect(FontLabel, FontBox, UiText.PreferencesFont);
        Connect(SizeLabel, SizeBox, UiText.PreferencesSize);
        Connect(ConnectionsLabel, ConnectionsBox, UiText.PreferencesConnections);
        Connect(SocksLabel, SocksBox, UiText.PreferencesSocks);
        Check(PicturesBox, UiText.PreferencesPictures, current.Pictures);
        Check(OptionBox, UiText.PreferencesOption, current.LeftOptionAsAlt);
        OptionBox.IsVisible = os.HasCommandKey;
        Check(PreviewBox, UiText.PreferencesPreviewIcon, current.PreviewIcon);
        PreviewBox.IsVisible = os.WindowPreview == WindowPreview.Taskbar;
        Check(RecentBox, UiText.PreferencesRecentHosts, current.RecentHosts);
        Check(DebugBox, UiText.PreferencesDebugLog, current.DebugLogFile);
        TunnelHint.Text = Messages.Get(UiText.PreferencesTunnelHint);
        AutomationProperties.SetHelpText(ConnectionsBox, TunnelHint.Text);
        AutomationProperties.SetHelpText(SocksBox, TunnelHint.Text);
        OkButton.Content = Messages.Get(UiText.ButtonOk);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        OkButton.Click += (_, _) =>
        {
            var error = submit(Chosen());
            ErrorArea.Show(ErrorText, error);
            if (error is null)
            {
                Close();
            }
        };
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => ThemeBox.Focus();
        Closed += (_, _) => Ended?.Invoke();
    }

    /// <inheritdoc/>
    public event Action? Ended;

    /// <inheritdoc/>
    public void ShowFonts(IReadOnlyList<string> families) => _fonts.Show(families);

    private Preferences Chosen() =>
        _current with
        {
            Theme = _theme(),
            Colors = _scheme(),
            FontFamily = _fonts.Chosen,
            FontSize = _size(),
            Pictures = PicturesBox.IsChecked == true,
            LeftOptionAsAlt = OptionBox.IsChecked == true,
            PreviewIcon = PreviewBox.IsChecked == true,
            RecentHosts = RecentBox.IsChecked == true,
            Tunnel = new TunnelSettings(_most(), _socks()),
            DebugLogFile = DebugBox.IsChecked == true,
        };

    /// <summary>Fills a list and returns what reads the choice.</summary>
    private static Func<T> Fill<T>(
        ComboBox box,
        IReadOnlyList<T> choices,
        T current,
        Func<T, string> text
    )
    {
        box.ItemsSource = choices.Select(text).ToArray();
        box.SelectedIndex = choices.ToList().IndexOf(current);
        return () => choices[box.SelectedIndex];
    }

    private static int[] With(int[] usual, int current) =>
        [.. usual.Append(current).Distinct().Order()];

    private static string Label(UiText text) => Mnemonics.Plain(Messages.Get(text));

    private static void Check(CheckBox box, UiText text, bool isChecked) =>
        (box.Content, box.IsChecked) = (Messages.Get(text), isChecked);

    private static void Connect(Label label, Control box, UiText text)
    {
        label.Content = Messages.Get(text);
        label.Target = box;
        AutomationProperties.SetName(box, Label(text));
    }
}
