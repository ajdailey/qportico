using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Session;

/// <summary>
/// A question over a terminal. Enter takes the default button and Escape declines, also in one of
/// several tabs with a question. What was typed leaves the fields with the answer. Only a fresh press of Enter
/// or Escape counts, or of Space on a button: a held key can have been meant for the terminal or for the question
/// before. The repeats of a key that was pressed here do not reach the terminal.
/// </summary>
internal sealed partial class QuestionPanel : UserControl
{
    private readonly List<AnswerField> _fields = [];
    private readonly Action<IReadOnlyList<SecretText>?>? _answered;
    private readonly QuestionDefault _default;
    private AnswerField? _lastField;

    /// <summary>True when the answer goes out as soon as a paste ends.</summary>
    private bool _acceptWaits;

    /// <summary>Creates a panel without a question, for the designer.</summary>
    public QuestionPanel()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, TakeOnce, RoutingStrategies.Tunnel);
    }

    /// <summary>Creates a panel.</summary>
    /// <param name="form">The question.</param>
    /// <param name="answered">Takes the answers, or null.</param>
    /// <param name="alternative">Called for the second button that goes on.</param>
    internal QuestionPanel(
        QuestionForm form,
        Action<IReadOnlyList<SecretText>?> answered,
        Action alternative
    )
        : this()
    {
        _answered = answered;
        _default = form.Default;
        ComesUnasked = form.ComesUnasked;
        // Without a default button it takes the focus itself, so that Escape works and Enter does not.
        Focusable = _default == QuestionDefault.None;
        TitleText.Text = form.Title;
        AutomationProperties.SetName(this, form.Title);
        Set(BodyText, form.Text);
        Set(QuoteLabel, form.Quote is null ? null : form.QuoteLabel);
        Set(QuoteText, form.Quote);
        QuoteBox.IsVisible = form.Quote is not null;
        Set(SecondQuoteLabel, form.SecondQuote is null ? null : form.SecondQuoteLabel);
        Set(SecondQuoteText, form.SecondQuote);
        SecondQuoteBox.IsVisible = form.SecondQuote is not null;
        Set(HintText, form.Hint);
        foreach (var field in form.Fields)
        {
            Add(field);
        }
        AcceptButton.Content = Messages.Get(form.Accept);
        DeclineButton.Content = Messages.Get(form.Decline);
        AlternativeButton.IsVisible = form.Alternative is not null;
        AlternativeButton.Content = form.Alternative is { } other ? Messages.Get(other) : null;
        DefaultButton?.Classes.Add("accent");
        AlternativeButton.Click += (_, _) => alternative();
        AcceptButton.Click += (_, _) => Accept();
        DeclineButton.Click += (_, _) => Answer(null);
        if (ComesUnasked)
        {
            TakeFocus(false);
        }
    }

    /// <summary>Whether the terminal keeps the focus.</summary>
    internal bool ComesUnasked { get; }

    /// <summary>The fields.</summary>
    internal IReadOnlyList<AnswerField> Fields => _fields;

    /// <summary>The field the Edit menu works on, or null.</summary>
    internal AnswerField? EditField => _lastField ?? _fields.FirstOrDefault();

    /// <summary>The first field, the default button, or the panel when it has neither.</summary>
    internal Control First => _fields.Count > 0 ? _fields[0].Box : DefaultButton ?? (Control)this;

    private Button? DefaultButton =>
        _default switch
        {
            QuestionDefault.Accept => AcceptButton,
            QuestionDefault.Decline => DeclineButton,
            _ => null,
        };

    /// <summary>
    /// Moves the focus into a question that came unasked. Until then no click on its text and no Tab does, and
    /// afterwards none does once the focus has left it.
    /// </summary>
    internal void Enter()
    {
        TakeFocus(true);
        First.Focus(NavigationMethod.Tab);
    }

    /// <summary>
    /// Empties every field and ends the wait of <see cref="Accept"/>. A failure of a handler is
    /// passed on at the end.
    /// </summary>
    internal void Clear()
    {
        _acceptWaits = false;
        Exception? failure = null;
        foreach (var field in _fields)
        {
            try
            {
                field.Clear();
            }
            catch (Exception e)
            {
                // The other fields must not keep their passwords.
                failure ??= e;
            }
        }
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // A focused button has taken Enter itself.
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        if (e.Key == Key.Escape || (e.Key == Key.Enter && _default == QuestionDefault.Decline))
        {
            e.Handled = true;
            Answer(null);
        }
        else if (e.Key == Key.Enter && _default == QuestionDefault.Accept)
        {
            e.Handled = true;
            Accept();
        }
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (
            change.Property == IsKeyboardFocusWithinProperty
            && ComesUnasked
            && !change.GetNewValue<bool>()
        )
        {
            TakeFocus(false);
        }
    }

    /// <summary>Keeps the repeats of a held key from the buttons and from <see cref="OnKeyDown"/>.</summary>
    private static void TakeOnce(object? sender, KeyEventArgs e)
    {
        var decides =
            e.Key is Key.Enter or Key.Escape
            || (
                e.Key == Key.Space
                && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null
            );
        if (decides && HeldKey.IsRepeat)
        {
            e.Handled = true;
        }
        else if (decides)
        {
            // Now, as the answer can wait for a paste and the key can go up and down meanwhile.
            HeldKey.Spend();
        }
    }

    private void TakeFocus(bool can)
    {
        foreach (
            var control in (Control[])
                [
                    BodyText,
                    QuoteText,
                    SecondQuoteText,
                    HintText,
                    AcceptButton,
                    AlternativeButton,
                    DeclineButton,
                ]
        )
        {
            control.Focusable = can;
        }
    }

    private static void Set(TextBlock block, string? text)
    {
        block.Text = text;
        block.IsVisible = text is not null;
    }

    private void Add(QuestionField field)
    {
        var answer = AnswerField.Create(field);
        answer.Box.GotFocus += (_, _) => _lastField = answer;
        _fields.Add(answer);
        if (answer.Box is SecretField secret)
        {
            secret.PasteEnded += (_, e) => EndPaste(e.Taken);
            secret.UserEdited += (_, _) => _acceptWaits = false;
        }
        else if (answer.Box is TextBox open)
        {
            open.TextChanging += (_, _) => _acceptWaits = false;
        }
        // The toolkit takes "__" for the access key "_", so text without a key goes past it.
        object content = Mnemonics.Key(field.Label) is null
            ? new TextBlock
            {
                Text = Mnemonics.Plain(field.Label),
                TextWrapping = TextWrapping.Wrap,
            }
            : field.Label;
        var label = new Label { Content = content, Target = answer.Box };
        FieldList.Children.Add(new StackPanel { Spacing = 4, Children = { label, answer.View } });
    }

    /// <summary>
    /// Takes the answers, or waits for a paste, so that no half of an answer goes out. An edit ends
    /// the wait, as the paste would send what is typed so far.
    /// </summary>
    private void Accept()
    {
        _acceptWaits = _fields.Exists(field => field.Box is SecretField { IsPasting: true });
        if (_acceptWaits)
        {
            return;
        }
        var answers = new List<SecretText>();
        try
        {
            _fields.ForEach(field => answers.Add(field.Take()));
        }
        catch
        {
            // Without the lost part the rest is no answer.
            answers.ForEach(answer => answer.Dispose());
            Clear();
            throw;
        }
        Answer(answers);
    }

    /// <summary>After a paste that brought nothing the user decides again.</summary>
    private void EndPaste(bool taken)
    {
        _acceptWaits &= taken;
        if (_acceptWaits)
        {
            Accept();
        }
    }

    private void Answer(IReadOnlyList<SecretText>? answers)
    {
        // Also an access key.
        HeldKey.Spend();
        _acceptWaits = false;
        _answered?.Invoke(answers);
    }
}
