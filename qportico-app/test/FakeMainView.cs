using System.Collections.Concurrent;
using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests;

/// <summary>Records what a controller shows.</summary>
internal sealed class FakeMainView : IMainView
{
    public event Action<CommandId>? CommandChosen;

    public event EventHandler? Closed;

    public event Action? CloseRequested;

    public event Action? SessionSelected;

    public event Action? DarkChanged;

    public bool IsDark { get; private set; }

    public ISessionView? SelectedSession { get; private set; }

    internal FakeHostsView HostsPanel { get; } = new();

    public IHostsView Hosts => HostsPanel;

    internal List<FakeSessionView> Sessions { get; } = [];

    internal Dictionary<CommandId, bool> Enabled { get; } = [];

    internal (string? Text, bool Warning) Protection { get; private set; }

    internal ConnectForm? Connect { get; private set; }

    internal Func<ConnectForm, string?>? Submit { get; private set; }

    internal string? CloseQuestion { get; private set; }

    internal Action<bool>? CloseAnswer { get; private set; }

    internal string Clipboard { get; set; } = "";

    /// <summary>True for a clipboard that takes nothing.</summary>
    internal bool CannotCopy { get; set; }

    internal string Primary { get; set; } = "";

    public string Toolkit => "Fake 1.0";

    internal string? Title { get; private set; }

    internal ThemeMode? Theme { get; private set; }

    internal Dictionary<CommandId, bool> Marks { get; } = [];

    internal List<bool> Busy { get; } = [];

    internal string? Notice { get; private set; }

    internal bool WarningMarker { get; private set; }

    internal AboutInfo? About { get; private set; }

    internal string? Licenses { get; private set; }

    internal string? Text { get; private set; }

    internal string? Copied { get; private set; }

    internal string? Folder { get; private set; }

    internal Uri? Page { get; private set; }

    internal bool LaunchFails { get; set; }

    internal bool IsClosed { get; private set; }

    public void SetTitle(string title) => Title = title;

    public void SetTheme(ThemeMode mode) => Theme = mode;

    public void SetMark(CommandId command, bool marked) => Marks[command] = marked;

    public void SetEnabled(CommandId command, bool enabled) => Enabled[command] = enabled;

    public ISessionView AddSession()
    {
        var session = new FakeSessionView(this);
        Sessions.Add(session);
        Select(session);
        return session;
    }

    public void RemoveSession(ISessionView session)
    {
        Sessions.Remove((FakeSessionView)session);
        Select(Sessions.LastOrDefault());
    }

    public void SelectSession(ISessionView session) => Select((FakeSessionView)session);

    public void SelectNeighbor(int places)
    {
        var index = Sessions.IndexOf((FakeSessionView)SelectedSession!);
        Select(Sessions[(index + places + Sessions.Count) % Sessions.Count]);
    }

    public void ShowProtection(string? text, bool warning) => Protection = (text, warning);

    public void AskConnect(
        ConnectForm fields,
        IReadOnlyList<HostGroupChoice> groups,
        Action<ConnectForm, Action<string?>> submit
    ) => (Connect, Submit) = (fields, form =>
        {
            Answers.Clear();
            submit(form, Answers.Add);
            return Answers.FirstOrDefault();
        });

    /// <summary>What the Connect dialog got for its last fields: an error, or null to close.</summary>
    internal List<string?> Answers { get; } = [];

    /// <summary>The Preferences dialog: what it shows, and what takes its answer.</summary>
    internal (Preferences Shown, Func<Preferences, string?> Submit)? Preferences
    {
        get;
        private set;
    }

    internal bool PreviewIcon { get; private set; }

    public IPreferencesView? ShowPreferences(
        Preferences current,
        Func<Preferences, string?> submit,
        bool isFontRefused
    )
    {
        Preferences = (current, submit);
        IsFontRefused = isFontRefused;
        return Dialog = new FakePreferencesView();
    }

    internal bool IsFontRefused { get; private set; }

    internal FakePreferencesView? Dialog { get; private set; }

    internal FakeFontReader FontReader { get; } = new();

    public IFontReader Fonts => FontReader;

    public void SetPreviewIcon(bool isOn) => PreviewIcon = isOn;

    public void AskClose(string text, Action<bool> answered) =>
        (CloseQuestion, CloseAnswer) = (text, answered);

    public void ReadClipboard(Action<string> read, ClipboardKind kind = ClipboardKind.Clipboard) =>
        read(kind == ClipboardKind.Primary ? Primary : Clipboard);

    public void SetBusy(bool busy) => Busy.Add(busy);

    public void ShowNotice(string message) => Notice = message;

    public void ShowWarningMarker(bool shown) => WarningMarker = shown;

    public void ShowAbout(AboutInfo about, string licenses) =>
        (About, Licenses) = (about, licenses);

    /// <summary>The proportional or missing font.</summary>
    internal string? BadFont { get; init; }

    public bool IsFixedWidth(string family) => family != BadFont;

    public void ShowText(string title, string text, bool atEnd) => Text = text;

    public void CopyText(string text, Action? failed, ClipboardKind kind = ClipboardKind.Clipboard)
    {
        if (CannotCopy)
        {
            failed?.Invoke();
            return;
        }
        if (kind == ClipboardKind.Primary)
        {
            Primary = text;
        }
        else
        {
            Copied = text;
        }
    }

    /// <summary>What <see cref="PreparePicture"/> does first, on the worker.</summary>
    internal Action<CancellationToken>? Preparing { get; set; }

    internal ConcurrentQueue<FakeClipboardPicture> Prepared { get; } = [];

    internal FakeClipboardPicture? CopiedPicture { get; private set; }

    /// <summary>The open dialog: the name it suggests and what takes its answer.</summary>
    internal (string Name, Action<string?> Chosen, Action Failed)? PictureFile { get; set; }

    public IClipboardPicture PreparePicture(TerminalPicture picture, CancellationToken cancel)
    {
        var prepared = new FakeClipboardPicture(picture);
        Prepared.Enqueue(prepared);
        Preparing?.Invoke(cancel);
        return prepared;
    }

    public void CopyPicture(IClipboardPicture picture, Action failed)
    {
        if (CannotCopy)
        {
            picture.Dispose();
            failed();
            return;
        }
        CopiedPicture = (FakeClipboardPicture)picture;
    }

    public void AskPictureFile(string name, Action<string?> chosen, Action failed) =>
        PictureFile = (name, chosen, failed);

    public void OpenFolder(string folder, Action failed)
    {
        Folder = folder;
        FailIfAsked(failed);
    }

    public void OpenPage(Uri page, Action failed)
    {
        Page = page;
        FailIfAsked(failed);
    }

    public void CloseNow()
    {
        IsClosed = true;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    internal void Select(FakeSessionView? session)
    {
        SelectedSession = session;
        SessionSelected?.Invoke();
        Sessions.ForEach(each => each.Watch());
    }

    internal bool IsActive { get; private set; } = true;

    internal void SetActive(bool isActive)
    {
        IsActive = isActive;
        Sessions.ForEach(each => each.Watch());
    }

    internal void RequestClose() => CloseRequested?.Invoke();

    internal void SetDark(bool dark)
    {
        IsDark = dark;
        DarkChanged?.Invoke();
    }

    internal void Choose(CommandId command) => CommandChosen?.Invoke(command);

    private void FailIfAsked(Action failed)
    {
        if (LaunchFails)
        {
            failed();
        }
    }
}

/// <summary>A picture on its way to the clipboard.</summary>
internal sealed class FakeClipboardPicture(TerminalPicture picture) : IClipboardPicture
{
    internal TerminalPicture Picture => picture;

    internal bool IsDisposed { get; private set; }

    public void Dispose() => IsDisposed = true;
}

/// <summary>The Preferences dialog.</summary>
internal sealed class FakePreferencesView : IPreferencesView
{
    public event Action? Ended;

    /// <summary>The fonts it got; null before.</summary>
    internal IReadOnlyList<string>? Fonts { get; private set; }

    public void ShowFonts(IReadOnlyList<string> families)
    {
        Assert.Null(Fonts);
        Fonts = families;
    }

    internal void Close() => Ended?.Invoke();
}

/// <summary>Installed fonts of a test.</summary>
internal sealed class FakeFontReader : IFontReader
{
    /// <summary>The names; a function can throw.</summary>
    internal Func<IReadOnlyList<string>> Installed { get; set; } = () => ["Mock Mono"];

    internal Func<string, bool> Measure { get; set; } = _ => true;

    internal ConcurrentQueue<string> Measured { get; } = [];

    public IReadOnlyList<string> Names() => Installed();

    public bool IsFixedWidth(string family)
    {
        Measured.Enqueue(family);
        return Measure(family);
    }
}
