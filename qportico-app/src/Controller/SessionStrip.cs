using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>
/// The message above the terminal of a session. It shows one at a time: work in progress, hidden output, a pause of the
/// agent's questions, or the state with its notices. Runs on the UI thread.
/// </summary>
internal sealed class SessionStrip
{
    private readonly ISessionView _view;
    private readonly ConfigNotices _configNotes;
    private SessionMessage? _message;

    /// <summary>The user has dismissed the message of <see cref="State"/>, and a later notice must not bring it back.</summary>
    private bool _isStateRead;
    private HiddenOutput _hidden;
    private SessionMessage? _work;

    /// <summary>Creates the strip of a tab.</summary>
    /// <param name="view">The tab.</param>
    /// <param name="configNotes">What the configuration files have to say, each once.</param>
    internal SessionStrip(ISessionView view, ConfigNotices configNotes)
    {
        _view = view;
        _configNotes = configNotes;
        Pause = new AgentPauseNotice(Refresh);
    }

    /// <summary>What the session does; change it with <see cref="Enter"/>.</summary>
    internal SessionState State { get; private set; } = new SessionConnecting();

    /// <summary>The notices of the connection. Call <see cref="Show"/> after a change.</summary>
    internal LoginNotices Notices { get; } = new();

    internal AgentPauseNotice Pause { get; }

    /// <summary>True when the message can be dismissed.</summary>
    internal bool HasDismissible => _message?.Actions.Contains(MessageAction.Dismiss) == true;

    /// <summary>True when the session can connect again.</summary>
    internal bool HasEnded => _message?.Actions.Contains(MessageAction.ConnectAgain) == true;

    /// <summary>Takes a new state. Call <see cref="Show"/> to show it.</summary>
    internal void Enter(SessionState state)
    {
        State = state;
        _isStateRead = false;
    }

    /// <summary>Shows the message of the state and the notices.</summary>
    internal void Show(Destination destination)
    {
        _message = NoticeTexts.Message(State, destination, Notices, _isStateRead);
        Refresh();
    }

    internal void Dismiss()
    {
        _message = null;
        _isStateRead = true;
        Notices.Clear();
        Refresh();
    }

    /// <summary>Shows a message over the others, or takes it away.</summary>
    internal void ShowWork(SessionMessage? message)
    {
        if (_work != message)
        {
            _work = message;
            Refresh();
        }
    }

    internal void ShowHidden(HiddenOutput hidden)
    {
        _hidden = hidden;
        Refresh();
    }

    /// <summary>The lines of the configuration count as told once the message with them shows in the selected tab.</summary>
    internal void SeeNotes()
    {
        if (
            _view.IsShown
            && State is not SessionConnecting
            && _message is { } message
            && ReferenceEquals(message, Shown)
        )
        {
            _configNotes.Shown(Notices);
        }
    }

    /// <summary>What the strip shows. The state's message comes back once the output shows again.</summary>
    private SessionMessage? Shown =>
        _work
        ?? (
            State is SessionConnected
                ? SessionTexts.Hidden(_hidden) ?? Pause.Message ?? _message
                : _message
        );

    private void Refresh()
    {
        _view.ShowMessage(Shown);
        SeeNotes();
    }
}
