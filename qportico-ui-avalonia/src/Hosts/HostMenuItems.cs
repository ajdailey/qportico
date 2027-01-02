using Avalonia.Controls;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.Ui.Hosts;

/// <summary>Makes the items of a menu in the panel with the hosts.</summary>
internal static class HostMenuItems
{
    /// <summary>Adds the entries.</summary>
    /// <param name="items">Where to.</param>
    /// <param name="entries">The entries; null is a line between two groups of them.</param>
    /// <param name="chosen">Called with the entry the user chooses.</param>
    internal static void Fill(
        ItemCollection items,
        IReadOnlyList<HostMenuEntry?> entries,
        Action<HostMenuEntry> chosen
    )
    {
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                items.Add(new Separator());
                continue;
            }
            var item = new MenuItem
            {
                Header = entry.GroupName is { } name
                    ? Mnemonics.Literal(name)
                    : Messages.Get(entry.Text),
                IsEnabled = entry.IsEnabled,
                ToggleType = entry.IsChecked is null
                    ? MenuItemToggleType.None
                    : MenuItemToggleType.CheckBox,
                IsChecked = entry.IsChecked == true,
            };
            if (entry.Entries.Count > 0)
            {
                Fill(item.Items, entry.Entries, chosen);
            }
            else
            {
                item.Click += (_, _) => chosen(entry);
            }
            items.Add(item);
        }
    }
}
