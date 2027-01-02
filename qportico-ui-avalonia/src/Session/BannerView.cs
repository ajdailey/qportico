using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using QPortico.App.View;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Session;

/// <summary>
/// Shows the banners of the hosts on a way. A mark is a line of its own at the left edge. The text below it is set in
/// as a whole, wrapped lines too, so no text of a host can stand where a mark does.
/// </summary>
/// <remarks>The last banner has controls that stay, because a screen reader reads out a change of their text.</remarks>
internal sealed class BannerView
{
    /// <summary>How far a text below a mark is set in.</summary>
    internal const double Indent = 24;

    private const double _gap = 8;
    private static readonly FontFamily _font = new("Consolas,Menlo,DejaVu Sans Mono,monospace");

    private readonly Panel _panel;
    private readonly TextBlock _mark = NewMark();
    private readonly LiveArea _markArea = new();
    private readonly SelectableTextBlock _text = NewText();

    /// <param name="panel">Gets the banners, one below the other.</param>
    internal BannerView(Panel panel)
    {
        _panel = panel;
        _markArea.Child = _mark;
        _panel.Children.AddRange([_markArea, _text]);
        AutomationProperties.SetLiveSetting(_mark, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
    }

    /// <summary>Shows the banners in place of the earlier ones.</summary>
    internal void Show(IReadOnlyList<HostBanner> banners)
    {
        _panel.Children.RemoveRange(0, _panel.Children.Count - 2);
        for (var i = 0; i < banners.Count - 1; i++)
        {
            var (mark, text) = (NewMark(), NewText());
            mark.IsVisible = banners[i].Mark is not null;
            Fill(mark, text, banners[i], isFirst: i == 0);
            _panel.Children.InsertRange(i * 2, [mark, text]);
        }
        var last = banners.Count > 0 ? banners[^1] : new HostBanner(null, "");
        _markArea.IsOpen = last.Mark is not null;
        Fill(_mark, _text, last, isFirst: banners.Count < 2);
    }

    private static void Fill(
        TextBlock mark,
        SelectableTextBlock text,
        HostBanner banner,
        bool isFirst
    )
    {
        mark.Text = banner.Mark;
        mark.Margin = new Thickness(0, isFirst ? 0 : _gap, 0, 0);
        text.Text = banner.Text;
        text.Margin = new Thickness(banner.Mark is null ? 0 : Indent, 0, 0, 0);
    }

    private static TextBlock NewMark() =>
        new() { FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap };

    private static SelectableTextBlock NewText() =>
        new() { TextWrapping = TextWrapping.Wrap, FontFamily = _font };
}
