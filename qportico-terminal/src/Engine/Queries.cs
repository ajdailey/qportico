namespace QPortico.Terminal.Engine;

/// <summary>
/// Finds the answer to a query. What is not here gets no answer, among it the title, the window, a
/// checksum, the clipboard and the program's version.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="modes">The modes.</param>
/// <param name="palette">Tells whether the user's background is light.</param>
/// <param name="graphics">Answers what concerns pictures.</param>
/// <param name="replies">Answers.</param>
internal sealed class Queries(
    Screen screen,
    ModeSet modes,
    Palette palette,
    GraphicsReport graphics,
    Replies replies
)
{
    private const char No = '\0';

    /// <summary>Answers a control sequence that is a query; others are ignored.</summary>
    /// <param name="name">The sequence.</param>
    /// <param name="parameters">The parameters.</param>
    internal void Control(SequenceName name, Parameters parameters)
    {
        var first = parameters.Number(0);
        switch (name)
        {
            case (No, No, No, 'c') when first == 0:
                replies.Attributes(modes.ShowsPictures);
                break;
            case ('>', No, No, 'c') when first == 0:
                replies.SecondaryAttributes();
                break;
            case (No, No, No, 'n') when first == 5:
                replies.Status();
                break;
            case (No or '?', No, No, 'n') when first == 6:
                Position(extended: name.Marker == '?');
                break;
            case ('?', No, No, 'n') when first == 996:
                replies.Scheme(palette.IsLight);
                break;
            case ('?', No, No, 'u'):
                replies.Keys(modes.Keys.Current);
                break;
            case (No, '$', No, 'p'):
                replies.Mode(first, modes.ReportPlain(first), marked: false);
                break;
            case ('?', '$', No, 'p'):
                replies.Mode(first, modes.Report(first), marked: true);
                break;
            case (No, No, No, 't') when first == 18:
                replies.Size(screen.Lines, screen.Columns);
                break;
            default:
                graphics.Control(name, parameters);
                break;
        }
    }

    /// <summary>Answers <c>ESC Z</c>, an old form of <c>CSI c</c>; others are ignored.</summary>
    /// <param name="name">The sequence.</param>
    internal void Escape(SequenceName name)
    {
        if (name == new SequenceName(No, No, No, 'Z'))
        {
            replies.Attributes(modes.ShowsPictures);
        }
    }

    /// <summary>Answers a setting query.</summary>
    /// <param name="setting">What it asks for.</param>
    internal void Setting(ReadOnlySpan<byte> setting) =>
        replies.Setting(SettingReport.Read(setting, screen, modes));

    /// <summary>In origin mode the position counts from the margins.</summary>
    private void Position(bool extended)
    {
        var (top, left) = screen.Origin ? (screen.Margins.Top, screen.Margins.Left) : (0, 0);
        replies.Position(screen.Line - top + 1, screen.Column - left + 1, extended);
    }
}
