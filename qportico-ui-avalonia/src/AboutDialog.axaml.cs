using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using QPortico.App.About;
using QPortico.App.I18n;

namespace QPortico.Ui;

/// <summary>Help, About: the program, its environment and its license notices.</summary>
public sealed partial class AboutDialog : Window
{
    /// <summary>Creates the dialog without content, for the designer.</summary>
    public AboutDialog() => InitializeComponent();

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="about">What it shows.</param>
    /// <param name="licenses">The text behind the Licenses button.</param>
    public AboutDialog(AboutInfo about, string licenses)
        : this()
    {
        Title = Messages.Get(UiText.AboutTitle);
        NameText.Text = Messages.Format(UiText.DetailsVersion, about.Version);
        SummaryText.Text = Messages.Get(UiText.AboutSummary);
        ProjectLink.Content = AboutInfo.ProjectPage.ToString();
        ProjectLink.NavigateUri = AboutInfo.ProjectPage;
        CopyrightText.Text = Messages.Get(UiText.AboutCopyright);
        LicenseText.Text = Messages.Get(UiText.AboutLicense);
        DetailsText.Text = about.Details();
        LicensesButton.Content = Messages.Get(UiText.ButtonLicenses);
        LicensesButton.Click += (_, _) =>
            _ = new TextWindow(
                Messages.Get(UiText.LicensesTitle),
                licenses,
                atEnd: false
            ).ShowDialog(this);
        CopyButton.Content = Messages.Get(UiText.ButtonCopyDetails);
        CopyButton.Click += (_, _) => _ = Clipboard?.SetTextAsync(about.Details());
        OkButton.Content = Messages.Get(UiText.ButtonOk);
        OkButton.Click += (_, _) => Close();
        ActualThemeVariantChanged += (_, _) => ShowLogo();
        ShowLogo();
    }

    private void ShowLogo()
    {
        var name = ActualThemeVariant == ThemeVariant.Dark ? "qportico-256" : "qportico-light-256";
        using var png = AssetLoader.Open(
            new Uri($"avares://QPortico.Ui.Avalonia/icons/{name}.png")
        );
        Logo.Source = new Bitmap(png);
    }
}
