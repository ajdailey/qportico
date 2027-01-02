using Microsoft.Extensions.Logging;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>
/// Opens and closes sessions, runs the commands on the selected one, and gives all of them the
/// chosen colors and font. Runs on the UI thread.
/// </summary>
internal sealed class SessionsController
{
    private readonly IMainView _view;
    private readonly AppServices _services;
    private readonly SettingsSaver _saver;
    private readonly PictureExport _export;
    private readonly TimeProvider _clock;
    private readonly List<SessionController> _sessions = [];
    private string _colors;
    private FontSettings _font;
    private bool _pictures;
    private bool _leftOptionAsAlt;

    /// <summary>Raised when <see cref="Connected"/> changed.</summary>
    internal event Action? ConnectedChanged;

    /// <summary>Raised after each login.</summary>
    internal event Action<HostRequest>? LoggedIn;

    /// <summary>The number of connected sessions by the id of their saved host.</summary>
    internal IReadOnlyDictionary<string, int> Connected { get; private set; } =
        new Dictionary<string, int>();

    /// <summary>The notes that no session shows again.</summary>
    internal SeenNotes Seen { get; }

    /// <summary>The lines of the configuration without which sessions connect and do not ask.</summary>
    internal AllowedRoutes Routes { get; }

    /// <summary>The commands that start without a question.</summary>
    internal AllowedCommands Commands { get; }

    /// <summary>The font family to draw with; null for the platform's.</summary>
    private string? _family;

    /// <summary>Applies the saved colors and font.</summary>
    internal SessionsController(
        IMainView view,
        AppServices services,
        SettingsSaver saver,
        PictureExport export,
        TimeProvider clock
    )
    {
        _view = view;
        _services = services;
        _saver = saver;
        _export = export;
        _clock = clock;
        _colors = services.Settings.Current.Colors;
        _font = services.Settings.Current.Font;
        _pictures = services.Settings.Current.Pictures;
        _leftOptionAsAlt = services.Settings.Current.LeftOptionAsAlt;
        Seen = new SeenNotes(services.Settings.Current.Seen, change =>
            saver.Save(settings => settings with { Seen = change(settings.Seen) })
        );
        Routes = new AllowedRoutes(services.Settings.Current.AllowedRoutes, change =>
            saver.Save(settings => settings with { AllowedRoutes = change(settings.AllowedRoutes) })
        );
        Commands = new AllowedCommands(services.Settings.Current.AllowedCommands, change =>
            saver.Save(settings =>
                settings with
                {
                    AllowedCommands = change(settings.AllowedCommands),
                }
            )
        );
        _family = Usable(_font.Family);
        view.SessionSelected += () =>
        {
            _sessions.ForEach(session => session.ShownChanged());
            Selected?.View.SetAttention(false);
            Selected?.Update();
            Changed();
        };
        view.DarkChanged += () =>
        {
            if (_colors == ColorSchemes.FollowTheme)
            {
                ApplyColors();
            }
        };
        MarkColors();
        _view.SetMark(CommandId.Pictures, _pictures);
        _view.SetMark(CommandId.LeftOptionAsAlt, _leftOptionAsAlt);
        Changed();
    }

    /// <summary>Whether the terminals use the default font in place of the chosen one.</summary>
    internal bool IsFontRefused => _font.Family is not null && _family is null;

    /// <summary>The number of sessions closing the window would cut off.</summary>
    internal int LiveCount => _sessions.Count(session => session.State.IsLive);

    private SessionController? Selected =>
        _sessions.Find(session => session.View == _view.SelectedSession);

    private ColorScheme Scheme => ColorSchemes.Find(_colors, _view.IsDark);

    private TerminalLook Look =>
        new(
            Scheme.Terminal.Background,
            Scheme.Selection,
            Scheme.SelectionText,
            _family,
            _font.Effective(_services.Os.TerminalFontPoints)
        );

    /// <summary>
    /// Refuses a font whose letters differ in width, as they would run into each other. The setting
    /// stays, because the font can be installed later.
    /// </summary>
    private string? Usable(string? family)
    {
        if (family is null || _view.IsFixedWidth(family))
        {
            return family;
        }
        _services
            .Logs.CreateLogger<SessionsController>()
            .LogWarning("The font {Family} is not installed or not fixed-width", family);
        _view.ShowNotice(Messages.Format(UiText.NoticeFontRefused, family));
        return null;
    }

    /// <summary>Opens a tab and connects.</summary>
    /// <param name="request">Where to, as typed: the configuration files can add what it leaves out.</param>
    internal void Open(HostRequest request)
    {
        var session = new SessionController(
            _view.AddSession(),
            _services,
            request,
            this,
            Scheme,
            Look,
            _pictures,
            _clock
        );
        session.View.SetLeftOptionAsAlt(_leftOptionAsAlt);
        _sessions.Add(session);
        Changed();
    }

    /// <summary>Closes a tab.</summary>
    internal void Close(SessionController session)
    {
        _export.Cancel(session);
        session.Close();
        _sessions.Remove(session);
        _view.RemoveSession(session.View);
        Changed();
    }

    /// <summary>Selects the next connected session of a saved host, after the selected one.</summary>
    internal void Select(string hostId)
    {
        var from = Selected is { } selected ? _sessions.IndexOf(selected) + 1 : 0;
        var next = _sessions
            .Skip(from)
            .Concat(_sessions.Take(from))
            .FirstOrDefault(session => IsConnectedTo(session, hostId));
        if (next is not null)
        {
            _view.SelectSession(next.View);
        }
    }

    /// <summary>Tells the sessions that the list of saved hosts has changed.</summary>
    internal void HostsChanged() =>
        _sessions.ForEach(session => session.HostsChanged(_services.Sessions.SavedHosts));

    /// <summary>A session has logged in.</summary>
    internal void HasLoggedIn(HostRequest request) => LoggedIn?.Invoke(request);

    private static bool IsConnectedTo(SessionController session, string hostId) =>
        session is { State: SessionConnected, Request.Saved.Host.Id: var id } && id == hostId;

    private void CountConnected()
    {
        var now = _sessions
            .Where(session => session.State is SessionConnected)
            .Select(session => session.Request.Saved?.Host.Id)
            .OfType<string>()
            .CountBy(id => id)
            .ToDictionary();
        if (now.Count != Connected.Count || now.Except(Connected).Any())
        {
            Connected = now;
            ConnectedChanged?.Invoke();
        }
    }

    /// <summary>Ends every session, once the window has closed.</summary>
    internal void CloseAll()
    {
        foreach (var session in _sessions)
        {
            _export.Cancel(session);
            session.Close();
        }
        _sessions.Clear();
    }

    /// <summary>Shows the title, protection and commands of the selected session.</summary>
    internal void Changed()
    {
        var selected = Selected;
        _view.SetTitle(
            selected is null
                ? About.AppInfo.Name
                : Messages.Format(UiText.WindowTitle, selected.Title)
        );
        var protection = (selected?.State as SessionConnected)?.Protection;
        _view.ShowProtection(
            protection is null ? null : SessionTexts.Protection(protection),
            protection?.Level == Core.Security.KeyExchangeProtection.Classical
        );
        foreach (
            var command in new[]
            {
                CommandId.CloseTab,
                CommandId.Copy,
                CommandId.Paste,
                CommandId.SelectAll,
            }
        )
        {
            _view.SetEnabled(command, selected is not null);
        }
        _view.SetEnabled(CommandId.ConnectAgain, selected?.HasEnded == true);
        _view.SetEnabled(CommandId.ResetTerminal, selected?.State is SessionConnected);
        _view.SetEnabled(CommandId.DismissMessage, selected?.HasDismissible == true);
        _view.SetEnabled(CommandId.GoToQuestion, selected?.HasUnaskedQuestion == true);
        _view.SetEnabled(CommandId.HostBanner, selected?.HasBanner == true);
        _view.SetMark(CommandId.HostBanner, selected?.ShowsBanner == true);
        ShowPictureCommands(selected);
        _view.SetEnabled(CommandId.NextTab, _sessions.Count > 1);
        _view.SetEnabled(CommandId.PreviousTab, _sessions.Count > 1);
        CountConnected();
    }

    /// <summary>Enables the commands for pictures while the selected session shows one.</summary>
    internal void PictureChanged(SessionController session)
    {
        if (session == Selected)
        {
            ShowPictureCommands(session);
        }
    }

    /// <summary>Stops copying or saving a picture of a session.</summary>
    internal void CancelPicture(SessionController session) => _export.Cancel(session);

    internal void Copied(string text, ClipboardKind kind) =>
        _view.CopyText(
            text,
            // The primary selection follows each selection, and the user did not ask for a copy.
            kind == ClipboardKind.Primary
                ? null
                : () => _view.ShowNotice(Messages.Get(UiText.NoticeNotCopied)),
            kind
        );

    /// <summary>Pastes the text selected last in any program.</summary>
    internal void PastePrimary(SessionController session) =>
        _view.ReadClipboard(session.Paste, ClipboardKind.Primary);

    /// <summary>Changes the font size by steps of a point.</summary>
    internal void Zoom(int steps) => SetFont(_font.Zoomed(steps, _services.Os.TerminalFontPoints));

    /// <summary>Runs a command.</summary>
    /// <returns>False when it is not one of this controller's.</returns>
    internal bool Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.Connect:
                _view.AskConnect(
                    // Empty: a user or port here would win over the configuration file.
                    new ConnectForm("", "", ""),
                    Submit
                );
                break;
            case CommandId.ConnectAgain:
                Selected?.Choose(MessageAction.ConnectAgain);
                break;
            case CommandId.CloseTab:
                Selected?.Choose(MessageAction.CloseTab);
                break;
            case CommandId.DismissMessage:
                Selected?.DismissMessage();
                break;
            case CommandId.GoToQuestion:
                Selected?.GoToQuestion();
                break;
            case CommandId.HostBanner:
                Selected?.ToggleBanner();
                break;
            case CommandId.Pictures:
                SetPictures(!_pictures);
                break;
            case CommandId.LeftOptionAsAlt:
                SetLeftOptionAsAlt(!_leftOptionAsAlt);
                break;
            case CommandId.Copy:
                Selected?.Copy();
                break;
            case CommandId.Paste:
                if (Selected is { } session)
                {
                    _view.ReadClipboard(session.Paste);
                }
                break;
            case CommandId.SelectAll:
                Selected?.SelectAll();
                break;
            case CommandId.ResetTerminal:
                Selected?.ResetTerminal();
                break;
            case CommandId.CopyPicture:
                if (Selected is { } copied)
                {
                    _export.Copy(copied);
                }
                break;
            case CommandId.SavePicture:
                if (Selected is { } saved)
                {
                    _export.Save(saved);
                }
                break;
            case CommandId.NextTab:
                _view.SelectNeighbor(1);
                break;
            case CommandId.PreviousTab:
                _view.SelectNeighbor(-1);
                break;
            case CommandId.ZoomIn:
                Zoom(1);
                break;
            case CommandId.ZoomOut:
                Zoom(-1);
                break;
            case CommandId.ZoomReset:
                SetFont(_font with { Zoom = 0 });
                break;
            case CommandId.ColorsFollowTheme:
                SetColors(ColorSchemes.FollowTheme);
                break;
            default:
                if (
                    ColorSchemes.All.FirstOrDefault(each => each.Command == command)
                    is not { } chosen
                )
                {
                    return false;
                }
                SetColors(chosen.Id);
                break;
        }
        return true;
    }

    /// <summary>
    /// Reads the Connect dialog. A user or port in the host field, as in <c>user@host:22</c>, goes
    /// before the other fields.
    /// </summary>
    private string? Submit(ConnectForm fields)
    {
        var user = fields.User.Trim();
        _services.Names.Add(user);
        _services.Names.AddDestination(fields.Host.Trim());
        if (Destination.Parse(fields.Host.Trim()) is not { } host)
        {
            return Messages.Get(UiText.ConnectBadHost);
        }
        var number = fields.Port.Trim();
        var port = Destination.ParsePort(number);
        if (port is null && number.Length > 0)
        {
            return Messages.Get(UiText.ConnectBadPort);
        }
        if (host.User is null && user.Length > 0 && !Destination.IsUser(user))
        {
            return Messages.Get(UiText.ConnectBadUser);
        }
        Open(
            new Destination(
                host.Host,
                host.User ?? (user.Length == 0 ? null : user),
                host.Port ?? port
            )
        );
        return null;
    }

    private void ShowPictureCommands(SessionController? selected)
    {
        var has = selected?.View.Picture is not null;
        _view.SetEnabled(CommandId.CopyPicture, has);
        _view.SetEnabled(CommandId.SavePicture, has);
    }

    /// <summary>Colors every terminal, and saves it.</summary>
    /// <param name="id">The scheme's id, or to follow the mode.</param>
    internal void SetColors(string id)
    {
        _colors = id;
        MarkColors();
        ApplyColors();
        _saver.Save(settings => settings with { Colors = id });
    }

    /// <summary>Shows the pictures of programs or not, and saves it.</summary>
    internal void SetPictures(bool shown)
    {
        _pictures = shown;
        _view.SetMark(CommandId.Pictures, shown);
        _sessions.ForEach(session => session.SetPictures(shown));
        _saver.Save(settings => settings with { Pictures = shown });
    }

    /// <summary>Makes the left Option key Alt or not, and saves it.</summary>
    internal void SetLeftOptionAsAlt(bool on)
    {
        _leftOptionAsAlt = on;
        _view.SetMark(CommandId.LeftOptionAsAlt, on);
        _sessions.ForEach(session => session.View.SetLeftOptionAsAlt(on));
        _saver.Save(settings => settings with { LeftOptionAsAlt = on });
    }

    /// <summary>Changes the font of every terminal, and saves it.</summary>
    internal void SetFont(FontSettings font)
    {
        if (font == _font)
        {
            return;
        }
        var before = _font;
        _font = font;
        if (font.Family != before.Family)
        {
            _family = Usable(font.Family);
        }
        ApplyLook();
        if (font with { Family = null } != before with { Family = null })
        {
            var points = font.Effective(_services.Os.TerminalFontPoints);
            _view.ShowNotice(Messages.Format(UiText.NoticeFontSize, points));
        }
        _saver.Save(settings => settings with { Font = settings.Font.Changed(before, font) });
    }

    private void ApplyLook()
    {
        foreach (var session in _sessions)
        {
            session.SetLook(Look);
        }
    }

    private void ApplyColors()
    {
        ApplyLook();
        foreach (var session in _sessions)
        {
            session.SetColors(Scheme);
        }
    }

    private void MarkColors()
    {
        _view.SetMark(CommandId.ColorsFollowTheme, _colors == ColorSchemes.FollowTheme);
        foreach (var scheme in ColorSchemes.All)
        {
            _view.SetMark(scheme.Command, scheme.Id == _colors);
        }
    }
}
