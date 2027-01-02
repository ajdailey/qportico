using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using QPortico.App.View;

namespace QPortico.Ui.Hosts;

/// <summary>A row of the panel: a group with an arrow, a host with its address below the name, or a text.</summary>
internal sealed class HostRowView : DockPanel
{
    private const double _small = 12;

    private static readonly Geometry _open = Geometry.Parse("M 0,0 L 4,4 L 8,0");
    private static readonly Geometry _closed = Geometry.Parse("M 0,0 L 4,4 L 0,8");

    /// <summary>Draws a row.</summary>
    internal HostRowView(HostItem item)
    {
        // Without a background the gaps between the texts take no click.
        Background = Brushes.Transparent;
        if (item.Kind == HostItemKind.Group)
        {
            Margin = new Thickness(0, 4, 0, 0);
            AddArrow(item.IsOpen);
            AddRight(
                new TextBlock
                {
                    Text = item.Detail,
                    FontSize = _small,
                    Classes = { "detail" },
                }
            );
            Children.Add(NameText(item, FontWeight.Bold));
            return;
        }
        if (item.Sessions > 0)
        {
            AddSessions(item.Sessions);
        }
        var texts = new StackPanel { Margin = new Thickness(24, 5, 4, 5) };
        texts.Children.Add(NameText(item, FontWeight.Normal));
        if (item.Detail.Length > 0)
        {
            texts.Children.Add(
                new TextBlock
                {
                    Text = item.Detail,
                    FontSize = _small,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Classes = { "detail" },
                }
            );
        }
        Children.Add(texts);
    }

    private static TextBlock NameText(HostItem item, FontWeight weight)
    {
        var name = new TextBlock
        {
            Text = item.Name,
            FontWeight = weight,
            FontStyle = item.IsWarning ? FontStyle.Italic : FontStyle.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (item.Kind == HostItemKind.Message)
        {
            name.TextWrapping = TextWrapping.Wrap;
        }
        ToolTip.SetTip(name, item.Detail.Length == 0 ? item.Name : $"{item.Name}\n{item.Detail}");
        return name;
    }

    private void AddArrow(bool isOpen)
    {
        var arrow = new Panel { Width = 24, MinHeight = 28 };
        arrow.Children.Add(
            new Avalonia.Controls.Shapes.Path
            {
                Data = isOpen ? _open : _closed,
                StrokeThickness = 1.2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "arrow" },
            }
        );
        SetDock(arrow, Dock.Left);
        Children.Add(arrow);
    }

    private void AddSessions(int count)
    {
        var mark = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        mark.Children.Add(
            new Ellipse
            {
                Width = 8,
                Height = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "mark" },
            }
        );
        mark.Children.Add(
            new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), FontSize = _small }
        );
        AddRight(mark);
    }

    private void AddRight(Control control)
    {
        control.Margin = new Thickness(6, 0, 12, 0);
        control.VerticalAlignment = VerticalAlignment.Center;
        SetDock(control, Dock.Right);
        Children.Add(control);
    }
}
