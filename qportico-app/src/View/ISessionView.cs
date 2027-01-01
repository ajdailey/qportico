using QPortico.App.I18n;
using QPortico.Core.Security;
using QPortico.Core.Terminal;

namespace QPortico.App.View;

/// <summary>A session's tab, as its controller sees it. Call on the UI thread.</summary>
public interface ISessionView
{
    /// <summary>True while its tab is the selected one.</summary>
    bool IsShown { get; }

    /// <summary>Holds what the view draws pictures with. The session's worker fills it.</summary>
    IPictureCache Pictures { get; }

    /// <summary>
    /// The picture the commands for pictures mean, or null. While a menu is open it is the one of the moment the
    /// menu opened: in the context menu the one under the pointer, else <see cref="PictureChoice.Lowest"/>.
    /// </summary>
    TerminalPicture? Picture { get; }

    /// <summary>Names the receiver of what the user does. Call it once, before the rest.</summary>
    /// <param name="input">The receiver.</param>
    void Attach(ISessionInput input);

    /// <summary>Sets the tab's title and tool tip.</summary>
    /// <param name="title">The title, shown as plain text.</param>
    /// <param name="destination">Where the session goes, whatever the title says.</param>
    void SetTitle(string title, string destination);

    /// <summary>Marks a tab that is not shown as waiting for the user.</summary>
    /// <param name="waiting">True to mark it; selecting the tab clears it.</param>
    void SetAttention(bool waiting);

    /// <summary>Applies the font and the colors.</summary>
    /// <param name="look">The font and colors.</param>
    void SetLook(TerminalLook look);

    /// <summary>Makes the left Option key work as Alt, or type characters. Only macOS has the key.</summary>
    /// <param name="isAlt">True for Alt.</param>
    void SetLeftOptionAsAlt(bool isAlt);

    /// <summary>
    /// Calls <see cref="ISessionInput.Update"/> once before the next paint. Without a shown window
    /// that can be much later.
    /// </summary>
    void RequestUpdate();

    /// <summary>Shows a frame until the next.</summary>
    /// <param name="frame">The frame.</param>
    void ShowFrame(TerminalFrame frame);

    /// <summary>Shows a message below the terminal, or hides it.</summary>
    /// <param name="message">The message, or null.</param>
    void ShowMessage(SessionMessage? message);

    /// <summary>
    /// Shows the host's banner above the terminal, marked as text from the host and outside the area
    /// a program draws in, or hides it. Show each <see cref="HostBanner.Mark"/> in a way that no text of a host can
    /// look like, a wrapped line of it included.
    /// </summary>
    /// <param name="banners">One for each host, shown as plain text; null hides them.</param>
    void ShowBanner(IReadOnlyList<HostBanner>? banners);

    /// <summary>Shows a question over the terminal, in place of an earlier one.</summary>
    /// <param name="form">The question.</param>
    /// <param name="answered">
    /// Takes one answer for each field and disposes it, or null when the user declined. The
    /// question is gone then.
    /// </param>
    /// <param name="alternative">
    /// Called in place of <paramref name="answered"/> for <see cref="QuestionForm.Alternative"/>.
    /// </param>
    void Ask(
        QuestionForm form,
        Action<IReadOnlyList<SecretText>?> answered,
        Action? alternative = null
    );

    /// <summary>
    /// Moves the focus into a question with <see cref="QuestionForm.ComesUnasked"/>, which nothing else does. The
    /// terminal gets it back when the question goes.
    /// </summary>
    void FocusQuestion();

    /// <summary>Removes the question without an answer.</summary>
    void EndQuestion();
}

/// <summary>What the user does in a session's tab. Called on the UI thread; returns at once.</summary>
public interface ISessionInput
{
    /// <summary>The tab was selected, or the view is ready for the update asked for.</summary>
    void Update();

    /// <summary>A key went down, repeats or went up.</summary>
    void Press(TerminalKeyPress key);

    /// <summary>Typed text that belongs to no single key, such as that of an input method.</summary>
    void Type(string text);

    /// <summary>A mouse event for the program, other than a wheel step.</summary>
    void Mouse(TerminalMouse mouse);

    /// <summary>A wheel step.</summary>
    /// <param name="mouse">The step.</param>
    /// <param name="scroll">True when it scrolls whatever the program asked for.</param>
    void Wheel(TerminalMouse mouse, bool scroll);

    /// <summary>The terminal got or lost the focus.</summary>
    void Focus(bool focused);

    /// <summary>The size in cells or the size of a cell changed.</summary>
    /// <param name="size">The size in cells.</param>
    /// <param name="cell">The size of a cell in device pixels.</param>
    void Resize(TerminalSize size, CellPixels cell);

    /// <summary>The scroll bar moved.</summary>
    /// <param name="offset">The rows above the live screen.</param>
    void ScrollTo(int offset);

    /// <summary>A selection starts.</summary>
    void StartSelection(int column, int row, SelectionUnit unit);

    /// <summary>The selection's end moves.</summary>
    /// <param name="column">The column.</param>
    /// <param name="row">The visible row.</param>
    /// <param name="scrollRows">The rows to scroll back first, for a drag past the edge.</param>
    void ExtendSelection(int column, int row, int scrollRows);

    /// <summary>The user finished selecting with the mouse.</summary>
    void EndSelection();

    /// <summary>A middle click the program does not take.</summary>
    void MiddleClick();

    /// <summary>The selection goes.</summary>
    void ClearSelection();

    /// <summary>The user wants the text larger or smaller.</summary>
    /// <param name="steps">The steps.</param>
    void Zoom(int steps);

    /// <summary><see cref="ISessionView.Picture"/> can have changed.</summary>
    void PictureChanged();

    /// <summary>
    /// A question with <see cref="QuestionForm.ComesUnasked"/> has been drawn in the selected tab of the active
    /// window, or the user cannot see it any more. Each question
    /// that shows, also one that shows again, starts with false.
    /// </summary>
    /// <param name="isSeen">Whether the user can see it.</param>
    void SeeQuestion(bool isSeen);

    /// <summary>A button of the message below the terminal.</summary>
    void Choose(MessageAction action);
}

/// <summary>How terminals look.</summary>
/// <param name="Background">The background until the first frame.</param>
/// <param name="Selection">The background of selected text.</param>
/// <param name="SelectionText">Selected text.</param>
/// <param name="FontFamily">The font family, or null for the platform's.</param>
/// <param name="FontPoints">The font size in points.</param>
public sealed record TerminalLook(
    Rgb Background,
    Rgb Selection,
    Rgb SelectionText,
    string? FontFamily,
    int FontPoints
);

/// <summary>A message below the terminal.</summary>
/// <param name="Text">The text, shown as plain text.</param>
/// <param name="Severity">How serious it is.</param>
/// <param name="Actions">Its buttons.</param>
public sealed record SessionMessage(
    string Text,
    MessageSeverity Severity,
    IReadOnlyList<MessageAction> Actions
);

/// <summary>How serious a message is.</summary>
public enum MessageSeverity
{
    /// <summary>Nothing is wrong.</summary>
    Information,

    /// <summary>The user should know.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>A button of a message.</summary>
public enum MessageAction
{
    /// <summary>Ends the attempt to connect.</summary>
    Cancel,

    /// <summary>Connects again.</summary>
    ConnectAgain,

    /// <summary>Closes the tab.</summary>
    CloseTab,

    /// <summary>Ends what hides the output.</summary>
    ShowOutput,

    /// <summary>Stops copying or saving a picture.</summary>
    CancelPicture,

    /// <summary>Lets the host ask about the agent again.</summary>
    AllowQuestions,

    /// <summary>Hides the message.</summary>
    Dismiss,
}

/// <summary>A question over the terminal. Its texts are shown as plain text.</summary>
/// <param name="Title">The title.</param>
/// <param name="Accept">The button that sends the answers.</param>
/// <param name="Decline">The button that does not.</param>
public sealed record QuestionForm(string Title, UiText Accept, UiText Decline)
{
    /// <summary>The text under the title, or null.</summary>
    public string? Text { get; init; }

    /// <summary>What <see cref="Quote"/> is, or null.</summary>
    public string? QuoteLabel { get; init; }

    /// <summary>Text to compare or check, set apart from QPortico's own, or null.</summary>
    public string? Quote { get; init; }

    /// <summary>What <see cref="SecondQuote"/> is, or null.</summary>
    public string? SecondQuoteLabel { get; init; }

    /// <summary>A second text to check, set apart from the first, or null.</summary>
    public string? SecondQuote { get; init; }

    /// <summary>The text under the quotes, or null.</summary>
    public string? Hint { get; init; }

    /// <summary>What to fill in.</summary>
    public IReadOnlyList<QuestionField> Fields { get; init; } = [];

    /// <summary>A second button that goes on, or null.</summary>
    public UiText? Alternative { get; init; }

    /// <summary>
    /// True when it comes while the user types: the terminal keeps the focus, so no typed key answers it.
    /// </summary>
    public bool ComesUnasked { get; init; }

    /// <summary>What Enter does.</summary>
    public QuestionDefault Default { get; init; }
}

/// <summary>The answer that Enter gives.</summary>
public enum QuestionDefault
{
    /// <summary>It accepts.</summary>
    Accept,

    /// <summary>It declines, for a question where a quick answer is a risk.</summary>
    Decline,

    /// <summary>None, for a warning: the user has to choose a button.</summary>
    None,
}

/// <summary>A field of a question.</summary>
/// <param name="Label">The label; <c>_</c> marks the access key.</param>
/// <param name="Secret">True when the text must not show.</param>
public sealed record QuestionField(string Label, bool Secret);
