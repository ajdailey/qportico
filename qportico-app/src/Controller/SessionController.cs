using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>Connects a session with its tab. Runs on the UI thread.</summary>
internal sealed class SessionController : ISessionInput, ISessionListener
{
    private readonly ISessionView _view;
    private readonly SessionsController _owner;
    private readonly TerminalSession _session;
    private readonly bool _hasPrimary;
    private readonly LoginNotices _notices = new();
    private readonly ConfigNotices _configNotes;
    private readonly SessionAnswers _answers;
    private readonly QuestionDesk _questions;
    private readonly AgentPauseNotice _pause;
    private readonly string _questionKeys;
    private HostRequest _request;
    private Destination _destination;
    private SessionMessage? _message;

    /// <summary>The user has dismissed the message of <see cref="State"/>, and a later notice must not bring it back.</summary>
    private bool _isStateRead;
    private TerminalModes _modes;
    private IReadOnlyList<HostBanner> _banners = [];
    private HiddenOutput _hidden;
    private SessionMessage? _work;
    private bool _isShown = true;
    private bool _closed;

    /// <summary>Shows and starts a session.</summary>
    internal SessionController(
        ISessionView view,
        AppServices services,
        HostRequest request,
        SessionsController owner,
        ColorScheme scheme,
        TerminalLook look,
        bool showsPictures,
        TimeProvider clock
    )
    {
        _view = view;
        _request = request;
        _destination = request.Typed;
        _owner = owner;
        _configNotes = new ConfigNotices(owner.Seen);
        _questions = new QuestionDesk(view, clock, owner.Changed);
        _answers = new SessionAnswers(
            owner,
            clock,
            Asked,
            () => Choose(MessageAction.Cancel),
            route => _configNotes.Read(route.Doubt, _notices)
        );
        _pause = new AgentPauseNotice(ShowStrip);
        _questionKeys = Keymap.Defaults(services.Os.HasCommandKey).MenuText(CommandId.GoToQuestion);
        _hasPrimary = services.Os.HasPrimarySelection;
        Title = Name;
        _session = new TerminalSession(services, request, this, view.Pictures)
        {
            ShowsPictures = showsPictures,
        };
        view.Attach(this);
        view.SetTitle(Title, _destination.ToString());
        view.SetLook(look);
        ShowMessage();
        ShownChanged();
        _session.Start(scheme.Terminal);
    }

    /// <summary>The tab.</summary>
    internal ISessionView View => _view;

    /// <summary>What the session does.</summary>
    internal SessionState State { get; private set; } = new SessionConnecting();

    /// <summary>The tab's title: the program's, the saved host's name, or the destination.</summary>
    internal string Title { get; private set; }

    /// <summary>Where it connects to, with the saved host as it was at the start of the connection.</summary>
    internal HostRequest Request => _request;

    private string Name => _request.Saved?.Host.Name ?? _destination.ToString();

    /// <summary>True when the message can be dismissed.</summary>
    internal bool HasDismissible => _message?.Actions.Contains(MessageAction.Dismiss) == true;

    /// <summary>True when the host sent a banner.</summary>
    internal bool HasBanner => _banners.Count > 0;

    /// <summary>True while the banner shows.</summary>
    internal bool ShowsBanner { get; private set; }

    /// <summary>True when the session can connect again.</summary>
    internal bool HasEnded => _message?.Actions.Contains(MessageAction.ConnectAgain) == true;

    /// <summary>True while a question shows that has not taken the focus.</summary>
    internal bool HasUnaskedQuestion => _questions.HasUnasked;

    /// <summary>Moves the focus into that question.</summary>
    internal void GoToQuestion() => _questions.Enter();

    internal void SetLook(TerminalLook look) => _view.SetLook(look);

    /// <summary>Changes the starting colors, which resets colors the program set itself.</summary>
    internal void SetColors(ColorScheme scheme) => _session.SetColors(scheme.Terminal);

    /// <summary>Shows pictures that arrive later, or not; those that show stay.</summary>
    internal void SetPictures(bool shown) => _session.SetPictures(shown);

    /// <summary>Call it when another tab was selected: a hidden terminal gives its pictures back.</summary>
    internal void ShownChanged()
    {
        if (_isShown != _view.IsShown)
        {
            _isShown = _view.IsShown;
            _session.SetShown(_isShown);
            SeeNotes();
        }
    }

    /// <summary>Ends the session; results that still arrive are dropped.</summary>
    internal void Close()
    {
        _closed = true;
        _session.Close();
        _view.Pictures.Close();
    }

    /// <summary>Shows a message over the others, or takes it away.</summary>
    internal void ShowWork(SessionMessage? message)
    {
        if (!_closed && _work != message)
        {
            _work = message;
            ShowStrip();
        }
    }

    internal void Copy() => _session.Copy(ClipboardKind.Clipboard);

    /// <summary>Ends what a program turned on in the terminal; the text stays.</summary>
    internal void ResetTerminal() => _session.Reset();

    internal void SelectAll()
    {
        _session.SelectAll();
        EndSelection();
    }

    /// <summary>
    /// Pastes text. A program that cannot tell pasted text from typed runs each line at once, so
    /// several lines are confirmed first.
    /// </summary>
    internal void Paste(string text)
    {
        if (_closed || State is not SessionConnected || !_questions.TakesPaste)
        {
            return;
        }
        if (_modes.HasFlag(TerminalModes.BracketedPaste) || SessionTexts.LineEnds(text) == 0)
        {
            _session.Paste(text);
            return;
        }
        _questions.AskPaste(SessionTexts.PasteForm(text), () => _session.Paste(text));
    }

    internal void DismissMessage()
    {
        _message = null;
        _isStateRead = true;
        _notices.Clear();
        ShowStrip();
        _owner.Changed();
    }

    /// <summary>Hides the host's banner, or shows it again.</summary>
    internal void ToggleBanner() => ShowBanner(!ShowsBanner);

    public void Update()
    {
        if (_closed)
        {
            return;
        }
        var update = _session.Take(_view.IsShown);
        if (update.Title is { } title)
        {
            var clean = HostText.Clean(title, new(HostTextLength.Title));
            SetTitle(clean.Length == 0 ? Name : clean);
        }
        if (update.Bell && !_view.IsShown)
        {
            _view.SetAttention(true);
        }
        if (update.Frame is { } frame)
        {
            _modes = frame.Modes;
            _view.ShowFrame(frame);
        }
    }

    public void Press(TerminalKeyPress key) => _session.Press(key);

    public void Type(string text) => _session.Type(text);

    public void Mouse(TerminalMouse mouse) => _session.Mouse(mouse);

    public void Wheel(TerminalMouse mouse, bool scroll) => _session.Wheel(mouse, scroll);

    public void Focus(bool focused) => _session.Focus(focused);

    public void Resize(TerminalSize size, CellPixels cell) => _session.Resize(size, cell);

    public void ScrollTo(int offset) => _session.ScrollTo(offset);

    public void StartSelection(int column, int row, SelectionUnit unit) =>
        _session.StartSelection(column, row, unit);

    public void ExtendSelection(int column, int row, int scrollRows) =>
        _session.ExtendSelection(column, row, scrollRows);

    public void EndSelection()
    {
        if (_hasPrimary)
        {
            _session.Copy(ClipboardKind.Primary);
        }
    }

    public void MiddleClick()
    {
        if (_hasPrimary)
        {
            _owner.PastePrimary(this);
        }
    }

    public void ClearSelection() => _session.ClearSelection();

    public void Zoom(int steps) => _owner.Zoom(steps);

    public void PictureChanged() => _owner.PictureChanged(this);

    public void SeeQuestion(bool isSeen) => _questions.See(isSeen);

    public void Choose(MessageAction action)
    {
        switch (action)
        {
            case MessageAction.Cancel:
                _session.Cancel();
                break;
            case MessageAction.ConnectAgain:
                _session.ConnectAgain();
                break;
            case MessageAction.ShowOutput:
                _session.ShowOutput();
                break;
            case MessageAction.CancelPicture:
                _owner.CancelPicture(this);
                break;
            case MessageAction.AllowQuestions:
                _pause.Resume();
                break;
            case MessageAction.CloseTab:
                _owner.Close(this);
                break;
            case MessageAction.Dismiss:
                DismissMessage();
                break;
        }
    }

    public void StateChanged(SessionState state)
    {
        if (_closed)
        {
            return;
        }
        var isLogin = state is SessionConnected && State is not SessionConnected;
        State = state;
        _isStateRead = false;
        if (!state.IsLive)
        {
            _questions.End();
            if (!_view.IsShown)
            {
                _view.SetAttention(true);
            }
        }
        if (state is SessionConnecting { Request: { } request })
        {
            _notices.Clear();
            _request = request;
            _destination = request.Typed;
            SetTitle(Name);
        }
        ShowMessage();
        _owner.Changed();
        if (isLogin)
        {
            _owner.HasLoggedIn(_request);
        }
    }

    public void Asked(SessionQuestion question)
    {
        if (_closed)
        {
            return;
        }
        if (_answers.TryAnswer(question))
        {
            return;
        }
        _questions.Ask(
            question,
            SessionTexts.Form(
                question,
                _destination,
                _notices.ReplacedFor(question.JumpHost),
                _questionKeys
            ),
            answers =>
            {
                Settled(question);
                _answers.Answer(question, answers);
            },
            () =>
            {
                Settled(question);
                _answers.AnswerAlternative(question);
            }
        );
    }

    public void Settled(SessionQuestion question) => _questions.Settle(question);

    public void AgentPaused(SshAgentPause pause)
    {
        if (!_closed)
        {
            _pause.Show(pause);
        }
    }

    public void AgentPauseEnded(SshAgentPause pause)
    {
        if (!_closed)
        {
            _pause.End(pause);
        }
    }

    /// <summary>Shows a new banner, also when the user hid an earlier one.</summary>
    public void BannerChanged(IReadOnlyList<HostBanner> banners)
    {
        if (!_closed && !banners.SequenceEqual(_banners))
        {
            _banners = banners;
            ShowBanner(true);
        }
    }

    /// <summary>Notes it for the message that follows the login, or shows it at once after that.</summary>
    public void Noted(Action<LoginNotices> add)
    {
        if (_closed)
        {
            return;
        }
        add(_notices);
        if (State is not SessionConnecting)
        {
            ShowMessage();
            _owner.Changed();
        }
    }

    /// <summary>Names the real host from here on: a question must say who gets the answer.</summary>
    public void Resolved(HostPlan plan)
    {
        if (_closed)
        {
            return;
        }
        _destination = Destination.Of(plan.Target);
        _configNotes.Add(plan, _notices);
        SetTitle(Name);
        ShowMessage();
    }

    /// <summary>Says so when the list has other settings for the saved host than the connection.</summary>
    /// <param name="find">Finds a host by its id.</param>
    internal void HostsChanged(Func<string, SavedTarget?> find)
    {
        var isChanged =
            State.IsLive
            && _request.Saved is { } saved
            && find(saved.Host.Id) is { } now
            && !now.IsSameTarget(saved);
        if (isChanged != _notices.IsHostChanged)
        {
            _notices.IsHostChanged = isChanged;
            ShowMessage();
            _owner.Changed();
        }
    }

    public void UpdateReady()
    {
        if (!_closed)
        {
            _view.RequestUpdate();
        }
    }

    public void OutputHidden(HiddenOutput hidden)
    {
        if (!_closed)
        {
            _hidden = hidden;
            ShowStrip();
        }
    }

    public void Copied(string text, ClipboardKind kind) => _owner.Copied(text, kind);

    private void SetTitle(string title)
    {
        Title = title;
        _view.SetTitle(title, _destination.ToString());
        _owner.Changed();
    }

    private void ShowMessage()
    {
        _message = NoticeTexts.Message(State, _destination, _notices, _isStateRead);
        ShowStrip();
    }

    private void ShowStrip()
    {
        _view.ShowMessage(Shown);
        SeeNotes();
    }

    /// <summary>The lines of the configuration count as told once the message with them shows in the selected tab.</summary>
    private void SeeNotes()
    {
        if (
            _view.IsShown
            && State is not SessionConnecting
            && _message is { } message
            && ReferenceEquals(message, Shown)
        )
        {
            _configNotes.Shown(_notices);
        }
    }

    /// <summary>What the strip shows. The state's message comes back once the output shows again.</summary>
    private SessionMessage? Shown =>
        _work
        ?? (
            State is SessionConnected
                ? SessionTexts.Hidden(_hidden) ?? _pause.Message ?? _message
                : _message
        );

    private void ShowBanner(bool show)
    {
        ShowsBanner = show && HasBanner;
        _view.ShowBanner(ShowsBanner ? _banners : null);
        _owner.Changed();
    }
}
