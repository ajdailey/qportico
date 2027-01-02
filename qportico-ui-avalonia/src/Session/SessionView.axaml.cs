using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using QPortico.App.I18n;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Session;

/// <summary>A session's tab: the terminal, its scroll bar, a message and a question.</summary>
internal sealed partial class SessionView : UserControl, ISessionView
{
    /// <summary>The place of the message's buttons, which a question that comes unasked leaves free.</summary>
    private const double _underUnasked = 56;

    private readonly OsTraits _os;
    private readonly SessionTab _tab;
    private readonly UiActivity _activity;
    private readonly PictureCache _pictures = new();
    private ISessionInput? _input;
    private QuestionPanel? _question;
    private bool _updateAsked;
    private bool _showing;

    /// <summary>Counts the calls of <see cref="WatchQuestion"/>: only the frame of the last one counts.</summary>
    private int _look;

    private readonly BannerView _banners;

    /// <summary>Creates a view without a session, for the designer.</summary>
    public SessionView()
        : this(OsTraits.Current, new SessionTab(), null, new UiActivity()) { }

    /// <summary>Creates a view.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="tab">Its place in the tab strip.</param>
    /// <param name="menu">The context menu of the terminal.</param>
    /// <param name="activity">The trail of UI operations.</param>
    internal SessionView(OsTraits os, SessionTab tab, ContextMenu? menu, UiActivity activity)
    {
        InitializeComponent();
        _os = os;
        _tab = tab;
        _activity = activity;
        TerminalHost.ContextMenu = menu;
        PictureTarget = new PictureTarget(() => Terminal, () => _input?.PictureChanged());
        if (menu is not null)
        {
            PictureTarget.Follow(TerminalHost, menu);
        }
        _banners = new BannerView(BannerTexts);
        BannerMark.Text = Messages.Get(UiText.AskHostMark);
        AutomationProperties.SetName(BannerScroll, BannerMark.Text);
        // A long banner scrolls and leaves the terminal and a question most of the tab.
        SizeChanged += (_, e) => BannerScroll.MaxHeight = e.NewSize.Height / 4;
        AutomationProperties.SetName(Scrollback, Messages.Get(UiText.ScrollBarName));
        Scrollback.PropertyChanged += (_, change) =>
        {
            if (change.Property == RangeBase.ValueProperty && !_showing)
            {
                _input?.ScrollTo((int)Math.Round(Scrollback.Maximum - Scrollback.Value));
            }
        };
    }

    /// <inheritdoc/>
    public bool IsShown => IsVisible;

    /// <inheritdoc/>
    public IPictureCache Pictures => _pictures;

    /// <inheritdoc/>
    public TerminalPicture? Picture => PictureTarget.Picture;

    /// <summary>Chooses <see cref="Picture"/>.</summary>
    internal PictureTarget PictureTarget { get; }

    /// <summary>The terminal; null before <see cref="Attach"/>.</summary>
    internal TerminalControl? Terminal { get; private set; }

    /// <summary>The open question, or null.</summary>
    internal QuestionPanel? Question => _question;

    /// <summary>The tab's title.</summary>
    internal SessionTab Tab => _tab;

    /// <inheritdoc/>
    public void Attach(ISessionInput input)
    {
        _input = input;
        Terminal = new TerminalControl(_os, input, _activity, _pictures);
        TerminalHost.Child = Terminal;
        FocusInput();
    }

    /// <inheritdoc/>
    public void SetTitle(string title, string destination)
    {
        _tab.SetTitle(title, destination);
        if (Terminal is not null)
        {
            AutomationProperties.SetName(
                Terminal,
                Messages.Format(UiText.TerminalName, destination)
            );
        }
    }

    /// <inheritdoc/>
    public void SetAttention(bool waiting) => _tab.SetAttention(waiting);

    /// <inheritdoc/>
    public void SetLook(TerminalLook look) => Terminal!.SetLook(look);

    /// <inheritdoc/>
    public void SetLeftOptionAsAlt(bool isAlt) => Terminal!.LeftOptionAsAlt = isAlt;

    /// <inheritdoc/>
    public void RequestUpdate()
    {
        if (!_updateAsked && TopLevel.GetTopLevel(this) is { } window)
        {
            _updateAsked = true;
            window.RequestAnimationFrame(_ =>
            {
                _updateAsked = false;
                _activity.Run("session-frame", _input!.Update);
            });
        }
    }

    /// <inheritdoc/>
    public void ShowFrame(TerminalFrame frame)
    {
        Terminal!.Show(frame);
        _showing = true;
        Scrollback.Maximum = frame.ScrollbackRows;
        Scrollback.ViewportSize = frame.Size.Rows;
        Scrollback.LargeChange = frame.Size.Rows;
        Scrollback.SmallChange = 1;
        Scrollback.Value = frame.ScrollbackRows - frame.ScrollOffset;
        _showing = false;
        _input!.PictureChanged();
    }

    /// <inheritdoc/>
    public void ShowMessage(SessionMessage? message)
    {
        var hadFocus = Strip.IsKeyboardFocusWithin;
        StripArea.IsOpen = message is not null;
        StripButtons.Children.Clear();
        if (message is not null)
        {
            StripText.Text = message.Text;
            Strip.BorderBrush = message.Severity switch
            {
                MessageSeverity.Error => Brushes.Firebrick,
                MessageSeverity.Warning => Brushes.DarkOrange,
                _ => Brushes.SteelBlue,
            };
            AutomationProperties.SetLiveSetting(StripText, AutomationLiveSetting.Polite);
            // One that goes by itself covers the last rows, so the size does not change twice.
            var isShort = message.Actions.Any(action =>
                action
                    is MessageAction.Cancel
                        or MessageAction.ShowOutput
                        or MessageAction.CancelPicture
            );
            Grid.SetRow(StripArea, isShort ? 1 : 2);
            // It follows a click in a question, which leaves this place free, however many lines the text has.
            StripButtons.VerticalAlignment = message.Actions.Contains(MessageAction.AllowQuestions)
                ? VerticalAlignment.Bottom
                : VerticalAlignment.Center;
            foreach (var action in message.Actions)
            {
                StripButtons.Children.Add(Button(action));
            }
            // The toolkit keeps the old place of the buttons when only their width changes.
            StripRow.InvalidateMeasure();
            StripRow.InvalidateArrange();
        }
        if (hadFocus)
        {
            FocusInput();
        }
    }

    /// <inheritdoc/>
    public void ShowBanner(IReadOnlyList<HostBanner>? banners)
    {
        var hadFocus = BannerPanel.IsKeyboardFocusWithin;
        BannerArea.IsOpen = BannerMark.IsVisible = banners is not null;
        _banners.Show(banners ?? []);
        if (hadFocus && banners is null)
        {
            FocusInput();
        }
    }

    /// <inheritdoc/>
    public void Ask(
        QuestionForm form,
        Action<IReadOnlyList<SecretText>?> answered,
        Action? alternative = null
    )
    {
        var mayFocus = HasFocusOrNothingHas;
        EndQuestion();
        _question = new QuestionPanel(
            form,
            answers => EndQuestion(() => answered(answers)),
            () => EndQuestion(() => alternative?.Invoke())
        );
        if (form.ComesUnasked)
        {
            _question.Margin = new Thickness(0, 0, 0, _underUnasked);
        }
        QuestionHost.Children.Add(_question);
        WatchQuestion();
        if (mayFocus)
        {
            FocusInput();
        }
    }

    /// <inheritdoc/>
    public void FocusQuestion()
    {
        if (IsShown)
        {
            _question?.Enter();
        }
    }

    /// <inheritdoc/>
    public void EndQuestion()
    {
        if (_question is not { } question)
        {
            return;
        }
        _question = null;
        var hadFocus = question.IsKeyboardFocusWithin;
        try
        {
            QuestionHost.Children.Remove(question);
        }
        finally
        {
            // A handler of the focus can fail before every field has left the window.
            question.Clear();
        }
        if (hadFocus)
        {
            FocusInput();
        }
    }

    /// <summary>
    /// Ends the question and tells the answer, also when the end fails: the login waits for it, and
    /// its receiver clears the passwords.
    /// </summary>
    private void EndQuestion(Action answer)
    {
        try
        {
            EndQuestion();
        }
        finally
        {
            answer();
        }
    }

    /// <summary>
    /// Moves the focus to the question, or else to the terminal, which keeps it when the question comes unasked. One
    /// that is new gets it once the first layout has put it into the window.
    /// </summary>
    internal void FocusInput()
    {
        var question = _question is { ComesUnasked: false } ? _question : null;
        Control? target = question?.First ?? Terminal;
        if (!IsShown || target is null)
        {
            return;
        }
        if (target.IsAttachedToVisualTree())
        {
            target.Focus(question is null ? NavigationMethod.Unspecified : NavigationMethod.Tab);
            return;
        }
        target.AttachedToVisualTree += Attached;

        void Attached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            target.AttachedToVisualTree -= Attached;
            FocusInput();
        }
    }

    /// <summary>A hidden tab gives the memory of its pictures back.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            if (!IsVisible)
            {
                Terminal?.DropPictures();
            }
            _pictures.SetOpen(IsVisible);
            WatchQuestion();
        }
    }

    /// <summary>
    /// Tells whether the user can see a question that came unasked. Call it when that can have changed. A click
    /// that comes before the next frame was meant for something else.
    /// </summary>
    internal void WatchQuestion()
    {
        var look = ++_look;
        if (_question is not { ComesUnasked: true })
        {
            return;
        }
        _input?.SeeQuestion(false);
        if (IsShown && TopLevel.GetTopLevel(this) is Window { IsActive: true } window)
        {
            window.RequestAnimationFrame(_ =>
            {
                if (look == _look)
                {
                    _input?.SeeQuestion(true);
                }
            });
        }
    }

    /// <summary>True when taking the focus takes it from nothing else.</summary>
    private bool HasFocusOrNothingHas =>
        IsKeyboardFocusWithin
        || TopLevel.GetTopLevel(this)?.FocusManager.GetFocusedElement() is null;

    private Button Button(MessageAction action)
    {
        var button = new Button
        {
            Content = Messages.Get(
                action switch
                {
                    MessageAction.Cancel or MessageAction.CancelPicture => UiText.ButtonCancel,
                    MessageAction.ConnectAgain => UiText.ButtonConnectAgain,
                    MessageAction.CloseTab => UiText.ButtonCloseTab,
                    MessageAction.ShowOutput => UiText.ButtonShowOutput,
                    MessageAction.AllowQuestions => UiText.ButtonAllowQuestions,
                    _ => UiText.ButtonDismiss,
                }
            ),
        };
        button.Click += (_, _) => _input!.Choose(action);
        return button;
    }
}
