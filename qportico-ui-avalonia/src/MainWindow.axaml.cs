using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.I18n;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;
using QPortico.Ui.Session;
using QPortico.Ui.Terminal;

namespace QPortico.Ui;

/// <summary>The main window.</summary>
public sealed partial class MainWindow : Window, IMainView
{
    private readonly WindowBusyCursor _busyCursor;
    private readonly OsTraits _os;
    private readonly UiActivity _activity;
    private readonly UiTasks _tasks;
    private readonly Keymap _keymap;
    private readonly KeyMapper _keys;
    private readonly AltTap? _altTap;
    private bool _closeNow;
    private SessionView? _menuOwner;

    static MainWindow()
    {
        HeldKey.Register();
        MenuKeys.Register();
        // Class handlers come before the toolkit's own access key handler, which listens on the
        // window too.
        KeyDownEvent.AddClassHandler<Window>(HideAccessKeys, RoutingStrategies.Tunnel);
        KeyDownEvent.AddClassHandler<MainWindow>(
            (window, e) => window.PreviewKeyDown(e),
            RoutingStrategies.Tunnel
        );
        KeyUpEvent.AddClassHandler<MainWindow>(
            (window, e) => window._altTap?.Up(e),
            RoutingStrategies.Tunnel
        );
        ModifiedKeys.Register();
    }

    /// <summary>Creates the window for the running platform, for the designer.</summary>
    public MainWindow()
        : this(OsTraits.Current, new UiActivity(), NullLoggerFactory.Instance) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="activity">The trail of UI operations.</param>
    /// <param name="logs">Receives the failures of the window's tasks.</param>
    public MainWindow(OsTraits os, UiActivity activity, ILoggerFactory logs)
    {
        InitializeComponent();
        _activity = activity;
        _tasks = new UiTasks(activity, logs.CreateLogger<UiTasks>());
        Desktop = new Desktop(this, os, _tasks, activity);
        _busyCursor = new WindowBusyCursor(this, os.BusyCursor);
        _os = os;
        _keymap = Keymap.Defaults(os.HasCommandKey);
        _keys = new KeyMapper(os.HasCommandKey);
        MenuBar = MenuBar.Create(os);
        MenuBar.Attach(this, MenuHost, _keymap, Choose);
        MenuBar.Opened += () =>
        {
            _menuOwner = Tabs.Current;
            _menuOwner?.PictureTarget.Hold();
        };
        MenuBar.Closed += () =>
        {
            // The tab the menu opened over, which can be another than the one that shows now.
            _menuOwner?.PictureTarget.Release();
            _menuOwner = null;
            FocusSession();
        };
        if (!os.HasCommandKey)
        {
            AddHandler(GotFocusEvent, (_, e) =>
            {
                if (e.Source is TerminalControl)
                {
                    // The toolkit leaves them on when Alt with a letter moved the focus here.
                    ClearValue(AccessText.ShowAccessKeyProperty);
                }
            });
            _altTap = new AltTap(
                this,
                () => FocusManager.GetFocusedElement() is TerminalControl,
                MenuBar.Open
            );
        }
        Activated += (_, _) => FocusSession();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsActiveProperty)
            {
                Tabs.Current?.WatchQuestion();
            }
        };
        ActualThemeVariantChanged += (_, _) => DarkChanged?.Invoke();
        Tabs.Selected += () => SessionSelected?.Invoke();
        Tabs.CloseClicked += session =>
        {
            Tabs.Select(session);
            Choose(CommandId.CloseTab);
        };
        EmptyText.Text = Messages.Get(UiText.MainEmpty);
        WarningLink.Content = Messages.Get(UiText.StatusWarnings);
        ToolTip.SetTip(WarningLink, Messages.Get(UiText.StatusWarningsTip));
        WarningLink.Click += (_, _) => Choose(CommandId.ShowLog);
    }

    /// <inheritdoc/>
    public event Action<CommandId>? CommandChosen;

    /// <inheritdoc/>
    public event Action? CloseRequested;

    /// <inheritdoc/>
    public event Action? SessionSelected;

    /// <inheritdoc/>
    public event Action? DarkChanged;

    /// <inheritdoc/>
    public bool IsDark => ActualThemeVariant == ThemeVariant.Dark;

    /// <inheritdoc/>
    public ISessionView? SelectedSession => Tabs.Current;

    /// <inheritdoc/>
    public string Toolkit { get; } =
        "Avalonia "
        + typeof(Window)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    internal MenuBar MenuBar { get; }

    internal Desktop Desktop { get; }

    /// <inheritdoc/>
    public void SetTitle(string title) => Title = title;

    /// <inheritdoc/>
    public void SetTheme(ThemeMode mode)
    {
        Application.Current!.RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        SetMark(CommandId.ThemeSystem, mode == ThemeMode.System);
        SetMark(CommandId.ThemeLight, mode == ThemeMode.Light);
        SetMark(CommandId.ThemeDark, mode == ThemeMode.Dark);
    }

    /// <inheritdoc/>
    public void SetPreviewIcon(bool isOn) => MinimizedPicture.IsOn = isOn;

    /// <inheritdoc/>
    public void SetMark(CommandId command, bool marked) => MenuBar.SetMark(command, marked);

    /// <inheritdoc/>
    public void SetEnabled(CommandId command, bool enabled) => MenuBar.SetEnabled(command, enabled);

    /// <inheritdoc/>
    public ISessionView AddSession()
    {
        Tabs.IsVisible = true;
        EmptyText.IsVisible = false;
        return Tabs.Add(_os, TerminalMenu(), _activity);
    }

    /// <inheritdoc/>
    public void RemoveSession(ISessionView session)
    {
        Tabs.Remove(session);
        Tabs.IsVisible = Tabs.Current is not null;
        EmptyText.IsVisible = !Tabs.IsVisible;
    }

    /// <inheritdoc/>
    public void SelectNeighbor(int places) => Tabs.SelectNeighbor(places);

    /// <inheritdoc/>
    public void ShowProtection(string? text, bool warning)
    {
        ProtectionText.IsVisible = text is not null;
        ProtectionText.Text = text;
        ProtectionText.FontWeight = warning ? FontWeight.Bold : FontWeight.Normal;
    }

    /// <inheritdoc/>
    public void AskConnect(ConnectForm fields, Func<ConnectForm, string?> submit) =>
        ShowOver(new ConnectDialog(fields, submit));

    /// <inheritdoc/>
    public IPreferencesView? ShowPreferences(
        Preferences current,
        Func<Preferences, string?> submit,
        bool isFontRefused
    )
    {
        if (OwnedWindows.OfType<PreferencesDialog>().Any())
        {
            return null;
        }
        var dialog = new PreferencesDialog(current, _os, submit, isFontRefused);
        ShowOver(dialog);
        return dialog;
    }

    /// <inheritdoc/>
    public IFontReader Fonts { get; init; } = new InstalledFonts();

    /// <inheritdoc/>
    public void AskClose(string text, Action<bool> answered) =>
        ShowOver(new CloseDialog(text, answered));

    /// <inheritdoc/>
    public void SetBusy(bool busy) => _busyCursor.Set(busy);

    /// <inheritdoc/>
    public void ShowNotice(string message)
    {
        NoticeText.Text = message;
        ToolTip.SetTip(NoticeText, message);
    }

    /// <inheritdoc/>
    public void ShowWarningMarker(bool shown) => WarningLink.IsVisible = shown;

    /// <inheritdoc/>
    public void ShowAbout(AboutInfo about, string licenses) =>
        ShowOver(new AboutDialog(about, licenses, CopyFromDialog, OpenFromDialog, _tasks));

    /// <inheritdoc/>
    public void ShowText(string title, string text, bool atEnd)
    {
        var window = new TextWindow(title, text, atEnd, CopyFromDialog);
        _busyCursor.Apply(window);
        window.Show(this);
    }

    /// <inheritdoc/>
    public bool IsFixedWidth(string family) => CellFont.IsFixedWidth(family);

    /// <inheritdoc/>
    public void CopyText(
        string text,
        Action? failed,
        ClipboardKind kind = ClipboardKind.Clipboard
    ) => Desktop.CopyText(text, failed, kind);

    /// <inheritdoc/>
    public IClipboardPicture PreparePicture(TerminalPicture picture, CancellationToken cancel) =>
        Desktop.PreparePicture(picture, cancel);

    /// <inheritdoc/>
    public void CopyPicture(IClipboardPicture picture, Action failed) =>
        Desktop.CopyPicture(picture, failed);

    /// <inheritdoc/>
    public void AskPictureFile(string name, Action<string?> chosen, Action failed) =>
        Desktop.AskPictureFile(name, chosen, failed);

    /// <inheritdoc/>
    public void ReadClipboard(Action<string> read, ClipboardKind kind = ClipboardKind.Clipboard) =>
        Desktop.ReadText(read, kind);

    /// <inheritdoc/>
    public void CloseNow()
    {
        _closeNow = true;
        Close();
    }

    /// <inheritdoc/>
    public void OpenFolder(string folder, Action failed) => Desktop.OpenFolder(folder, failed);

    /// <inheritdoc/>
    public void OpenPage(Uri page, Action failed) => Desktop.OpenPage(page, failed);

    /// <summary>
    /// Leaves the user's request to close to the controller. The end of the system's session does
    /// not wait for an answer.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (
            !_closeNow
            && e.CloseReason != WindowCloseReason.OSShutdown
            && CloseRequested is { } request
        )
        {
            e.Cancel = true;
            request();
        }
        base.OnClosing(e);
    }

    /// <summary>Copies for a dialog, which has no place for a notice of its own.</summary>
    private void CopyFromDialog(string text) =>
        CopyText(text, () => ShowNotice(Messages.Get(UiText.NoticeNotCopied)));

    /// <summary>Opens a page for a dialog.</summary>
    private void OpenFromDialog(Uri page) =>
        OpenPage(page, () => ShowNotice(Messages.Format(UiText.NoticeNotOpened, page)));

    private void ShowOver(Window dialog)
    {
        _busyCursor.Apply(dialog);
        _tasks.Start("dialog", () => Modal.Open(dialog, this));
    }

    private ContextMenu TerminalMenu()
    {
        var menu = new ContextMenu();
        foreach (var entry in MenuTable.TerminalMenu)
        {
            menu.Items.Add(
                entry is MenuCommand command
                    ? new CommandMenuItem(command, _keymap, Choose)
                    : new Separator()
            );
        }
        menu.Closed += (_, _) => FocusSession();
        return menu;
    }

    /// <summary>Keeps Option from showing access keys on macOS, which has none.</summary>
    private static void HideAccessKeys(Window window, KeyEventArgs e)
    {
        WindowBase? owner = window;
        while (owner is not (null or MainWindow))
        {
            owner = owner.Owner;
        }
        e.Handled |=
            e.Key is Key.LeftAlt or Key.RightAlt && owner is MainWindow { _os.HasCommandKey: true };
    }

    private void PreviewKeyDown(KeyEventArgs e)
    {
        _altTap?.Down(e);
        if (!e.Handled && _keys.Stroke(e) is { } stroke && _keymap.Find(stroke) is { } command)
        {
            // Also while the item is disabled: a shortcut never reaches the program.
            e.Handled = true;
            if (MenuBar.IsEnabled(command))
            {
                Choose(command);
            }
        }
    }

    /// <summary>Gives the focus back to the session, unless something else has it.</summary>
    private void FocusSession()
    {
        if (
            IsActive
            && Tabs.Current is { } session
            && (
                FocusManager.GetFocusedElement() is not Visual focused
                || focused.FindAncestorOfType<Menu>(includeSelf: true) is not null
                || TopLevel.GetTopLevel(focused) != this
            )
        )
        {
            session.FocusInput();
        }
    }

    /// <summary>Runs a command; with a question open, the Edit menu works on its fields.</summary>
    private void Choose(CommandId command)
    {
        var field = Tabs.Current?.Question?.EditField;
        switch (command)
        {
            case CommandId.Copy when field is not null:
                field.Copy();
                break;
            case CommandId.Paste when field is not null:
                field.Paste();
                break;
            case CommandId.SelectAll when field is not null:
                field.SelectAll();
                break;
            default:
                CommandChosen?.Invoke(command);
                break;
        }
    }
}
