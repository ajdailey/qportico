using QPortico.App.Hosts;
using QPortico.App.View;

namespace QPortico.App.Tests;

/// <summary>Records what the panel with the hosts shows.</summary>
internal sealed class FakeHostsView : IHostsView
{
    public event Action? Activated;

    public event Action<string>? Searched;

    public event Action<string?>? Selected;

    public event Action<string, bool>? Toggled;

    public event Action<string?, HostAction, string?>? Chosen;

    public event Action<int>? Resized;

    public Func<string?, IReadOnlyList<HostMenuEntry?>> Menu { get; set; } = _ => [];

    internal bool IsShown { get; private set; }

    internal int Width { get; private set; }

    internal HostPanelContent Content { get; private set; } = new([], null, []);

    /// <summary>The number of times that the rows were set.</summary>
    internal int Fills { get; private set; }

    internal int SearchFocuses { get; private set; }

    internal string? SelectedKey { get; private set; }

    internal FakeHostEditView? Window { get; private set; }

    internal (ConfirmQuestion Text, Action Accept)? Question { get; private set; }

    internal IEnumerable<string> Names => Content.Items.Select(item => item.Name);

    public void SetShown(bool isShown) => IsShown = isShown;

    public void SetWidth(int width) => Width = width;

    public void FocusSearch() => SearchFocuses++;

    public void Show(HostPanelContent content)
    {
        Content = content;
        Fills++;
    }

    public void SelectItem(string key) => SelectedKey = key;

    public IHostEditView Edit(HostEditForm form, HostEditOptions options) =>
        Window = new FakeHostEditView(form, options);

    public void Ask(ConfirmQuestion question, Action accepted) => Question = (question, accepted);

    internal HostItem Item(string name) => Content.Items.First(item => item.Name == name);

    internal void Activate() => Activated?.Invoke();

    internal void Search(string text) => Searched?.Invoke(text);

    internal void SelectRow(string? name) => Selected?.Invoke(name is null ? null : Item(name).Key);

    internal void Toggle(string name, bool isOpen) => Toggled?.Invoke(Item(name).Key, isOpen);

    internal void Resize(int width) => Resized?.Invoke(width);

    internal void ChooseKey(string key, HostAction action) => Chosen?.Invoke(key, action, null);

    internal void Choose(string? name, HostAction action, string? groupId = null) =>
        Chosen?.Invoke(name is null ? null : Item(name).Key, action, groupId);

    /// <summary>The entry of a row's menu, or of its submenu.</summary>
    internal HostMenuEntry Entry(string name, HostAction action) =>
        Menu(Item(name).Key).OfType<HostMenuEntry>().Single(entry => entry.Action == action);
}

/// <summary>Records what the edit window shows.</summary>
internal sealed class FakeHostEditView(HostEditForm form, HostEditOptions options) : IHostEditView
{
    public event Action<HostEditForm>? Edited;

    public event Action<HostEditForm>? Submitted;

    public event Action? Ended;

    internal HostEditForm Form => form;

    internal HostEditOptions Options => options;

    internal HostSourceTexts? Sources { get; private set; }

    internal string? Error { get; private set; } = options.Error;

    internal HostFlaws Marked { get; private set; } = options.Flaws;

    internal bool IsSaving { get; private set; }

    internal bool IsClosed { get; private set; }

    public void ShowSources(HostSourceTexts texts) => Sources = texts;

    public void ShowError(string? text, HostFlaws fields) => (Error, Marked) = (text, fields);

    public void SetSaving(bool isSaving) => IsSaving = isSaving;

    public void CloseWindow()
    {
        IsClosed = true;
        Ended?.Invoke();
    }

    internal void Change(HostEditForm now) => Edited?.Invoke(now);

    internal void Submit(HostEditForm now) => Submitted?.Invoke(now);
}
