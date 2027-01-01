using System.Text;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using QPortico.App.I18n;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>Gives a screen reader the visible text of a terminal.</summary>
/// <param name="owner">The terminal.</param>
internal sealed class TerminalPeer(TerminalControl owner)
    : ControlAutomationPeer(owner),
        IValueProvider
{
    private string _told = "";

    /// <inheritdoc/>
    public bool IsReadOnly => true;

    /// <inheritdoc/>
    public string Value => Text(owner.Frame);

    /// <inheritdoc/>
    public void SetValue(string? value) =>
        throw new InvalidOperationException("A terminal's text cannot be set");

    /// <summary>
    /// Returns the text of a frame, without the blanks at the end of a row. A word stands at the first cell of
    /// each picture.
    /// </summary>
    /// <param name="frame">The frame, or null.</param>
    internal static string Text(TerminalFrame? frame)
    {
        if (frame is null)
        {
            return "";
        }
        var text = new StringBuilder();
        var pictures = Pictures(frame);
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            var start = text.Length;
            var cells = frame.Row(row);
            for (var column = 0; column < cells.Length; column++)
            {
                ref readonly var cell = ref cells[column];
                if (pictures.Contains((column, row)))
                {
                    // Blanks around it keep it apart from text.
                    text.Append(' ').Append(Messages.Get(UiText.PictureName)).Append(' ');
                }
                else if (cell.Width > 0)
                {
                    text.Append(cell.Text ?? " ");
                }
            }
            while (text.Length > start && text[^1] == ' ')
            {
                text.Length--;
            }
            text.Append('\n');
        }
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Returns the first cell of each picture. One in several places counts once, except that nothing tells empty
    /// frames of one picture from those of several.
    /// </summary>
    private static HashSet<(int Column, int Row)> Pictures(TerminalFrame frame)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return
        [
            .. frame
                .Pictures.Where(place => place.Picture is null || seen.Add(place.Picture))
                .Select(place => (place.Column, place.Row)),
        ];
    }

    /// <summary>Announces a new frame.</summary>
    internal void FrameChanged()
    {
        var text = Value;
        if (text != _told)
        {
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, _told, text);
            _told = text;
        }
    }

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() =>
        AutomationControlType.Document;

    /// <inheritdoc/>
    protected override bool IsContentElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsControlElementCore() => true;
}
