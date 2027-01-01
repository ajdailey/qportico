using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using QPortico.App.I18n;

namespace QPortico.Ui.Session;

/// <summary>
/// A tab: its title, a mark while it waits for the user, and a close button. The title can come from
/// the host, so it goes only into text blocks, which read no access keys. The tab does not take the
/// focus, which stays in the terminal.
/// </summary>
internal sealed class SessionTab : TabStripItem
{
    private readonly TextBlock _title = new()
    {
        MaxWidth = 220,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly Ellipse _mark = new()
    {
        Width = 8,
        Height = 8,
        Fill = Brushes.DarkOrange,
        IsVisible = false,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly TextBlock _tip = new() { TextWrapping = TextWrapping.Wrap };

    /// <summary>Creates a tab.</summary>
    internal SessionTab()
    {
        Focusable = false;
        FontSize = 13;
        MinHeight = 32;
        Padding = new Thickness(12, 4, 6, 4);
        CloseButton = new Button
        {
            Focusable = false,
            Padding = new Thickness(5),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L8,8 M8,0 L0,8"),
                [!Shape.StrokeProperty] = this[!ForegroundProperty],
                StrokeThickness = 1.2,
            },
        };
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { _mark, _title, CloseButton },
        };
        ToolTip.SetTip(this, _tip);
    }

    /// <summary>Closes the tab.</summary>
    internal Button CloseButton { get; }

    /// <summary>The title shown.</summary>
    internal string Title => _title.Text ?? "";

    /// <summary>True while the mark shows.</summary>
    internal bool HasAttention => _mark.IsVisible;

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(TabStripItem);

    /// <summary>Sets the title and the tool tip.</summary>
    /// <param name="title">The title.</param>
    /// <param name="destination">Where the session goes.</param>
    internal void SetTitle(string title, string destination)
    {
        _title.Text = title;
        _tip.Text = title == destination ? title : $"{title}\n{destination}";
        AutomationProperties.SetName(this, _tip.Text);
        AutomationProperties.SetName(CloseButton, Messages.Format(UiText.CloseTabName, title));
    }

    /// <summary>Shows or hides the mark.</summary>
    /// <param name="waiting">True to show it.</param>
    internal void SetAttention(bool waiting) => _mark.IsVisible = waiting;
}
