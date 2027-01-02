using Avalonia.Controls;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Session;

/// <summary>
/// The tabs. Every view stays in the window and only the selected one is visible, so a session
/// keeps its size, its question and what was typed in it.
/// </summary>
internal sealed partial class SessionTabs : UserControl
{
    private readonly List<SessionView> _views = [];

    /// <summary>Creates the tabs without a session.</summary>
    public SessionTabs()
    {
        InitializeComponent();
        Strip.SelectionChanged += (_, _) => ShowSelected();
    }

    /// <summary>Raised when another tab is selected, or none.</summary>
    internal event Action? Selected;

    /// <summary>Raised with the session whose close button was clicked.</summary>
    internal event Action<SessionView>? CloseClicked;

    /// <summary>The selected session, or null without one.</summary>
    internal SessionView? Current => _views.Find(view => view.Tab == Strip.SelectedItem);

    /// <summary>The sessions, in the order of their tabs.</summary>
    internal IReadOnlyList<SessionView> Sessions => _views;

    /// <summary>Adds a tab at the end and selects it.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="menu">The context menu of the terminal.</param>
    /// <param name="activity">The trail of UI operations.</param>
    internal SessionView Add(OsTraits os, ContextMenu menu, UiActivity activity)
    {
        var tab = new SessionTab();
        var view = new SessionView(os, tab, menu, activity) { IsVisible = false };
        tab.CloseButton.Click += (_, _) => CloseClicked?.Invoke(view);
        _views.Add(view);
        Views.Children.Add(view);
        Strip.Items.Add(tab);
        Strip.SelectedItem = tab;
        return view;
    }

    /// <summary>Removes a tab. When it was selected, its neighbor is next.</summary>
    /// <param name="session">The session.</param>
    internal void Remove(ISessionView session)
    {
        var index = _views.FindIndex(view => view == session);
        var view = _views[index];
        var wasCurrent = view == Current;
        _views.RemoveAt(index);
        Strip.Items.Remove(view.Tab);
        Views.Children.Remove(view);
        if (wasCurrent && _views.Count > 0)
        {
            Strip.SelectedItem = _views[Math.Min(index, _views.Count - 1)].Tab;
        }
        ShowSelected();
    }

    /// <summary>Selects a tab.</summary>
    /// <param name="session">The session.</param>
    internal void Select(SessionView session) => Strip.SelectedItem = session.Tab;

    /// <summary>Selects a tab by its distance from the selected one, going around.</summary>
    /// <param name="places">The distance.</param>
    internal void SelectNeighbor(int places)
    {
        if (Current is { } current)
        {
            var next = (_views.IndexOf(current) + places + _views.Count) % _views.Count;
            Strip.SelectedItem = _views[next].Tab;
            _views[next].Tab.BringIntoView();
        }
    }

    private void ShowSelected()
    {
        var current = Current;
        foreach (var view in _views)
        {
            view.IsVisible = view == current;
        }
        if (current is not null)
        {
            PeerTree.Connect(current);
            current.FocusInput();
        }
        Selected?.Invoke();
    }
}
