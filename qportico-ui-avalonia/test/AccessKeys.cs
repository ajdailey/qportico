using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using QPortico.App.I18n;

namespace QPortico.Ui.Tests;

/// <summary>Checks that labels have access keys of their own.</summary>
internal static class AccessKeys
{
    /// <summary>The buttons that Enter and Escape reach.</summary>
    private static readonly string[] _exempt =
    [
        Messages.Get(UiText.ButtonOk),
        Messages.Get(UiText.ButtonCancel),
        Messages.Get(UiText.ButtonClose),
    ];

    /// <summary>Checks a menu's items and those of its submenus.</summary>
    internal static void Check(IEnumerable<MenuItem> items)
    {
        var all = items.ToList();
        Check(all.Select(item => Assert.IsType<string>(item.Header)));
        Assert.All(all, item => CheckName(item, (string)item.Header!));
        foreach (var item in all.Where(item => item.Items.Count > 0))
        {
            Check(item.Items.OfType<MenuItem>());
        }
    }

    /// <summary>Checks the visible labels and buttons in a dialog or a question.</summary>
    internal static void CheckControls(Control root)
    {
        CheckNames(root);
        Check(
            root.GetVisualDescendants()
                .OfType<ContentControl>()
                .Where(control =>
                    control is Label or (Button and not HyperlinkButton)
                    && control.IsEffectivelyVisible
                )
                .Where(control => control.Content is not TextBlock)
                .Select(control => control.Content)
                .OfType<string>()
                .Where(text => text.Length > 0 && !_exempt.Contains(text))
        );
    }

    /// <summary>Checks that a screen reader gets each label without the mark of its key.</summary>
    /// <returns>How many labels it checked.</returns>
    internal static int CheckNames(Control root)
    {
        var all = root.GetVisualDescendants()
            .OfType<ContentControl>()
            .Where(control => control.Content is string { Length: > 0 })
            // The choice that a closed list shows, which a screen reader gets as the value of the list.
            .Where(control => control.TemplatedParent is not ComboBox)
            .ToList();
        Assert.All(all, control => CheckName(control, (string)control.Content!));
        return all.Count;
    }

    private static void CheckName(Control control, string label) =>
        Assert.Equal(
            Mnemonics.Plain(label),
            ControlAutomationPeer.CreatePeerForElement(control).GetName()
        );

    private static void Check(IEnumerable<string> labels)
    {
        var all = labels.ToList();
        Assert.NotEmpty(all);
        Assert.All(all, label => Assert.NotNull(Mnemonics.Key(label)));
        Assert.Equal(all.Count, all.Select(Mnemonics.Key).Distinct().Count());
    }
}
