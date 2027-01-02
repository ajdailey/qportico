using Avalonia.Controls;
using QPortico.App.I18n;

namespace QPortico.Ui.Dialogs;

/// <summary>
/// Asks before the window closes with sessions open, or before another step that cannot be taken back. Enter and Escape
/// decline.
/// </summary>
internal sealed partial class CloseDialog : Window
{
    /// <summary>Creates the dialog without a question, for the designer.</summary>
    public CloseDialog()
        : this("", _ => { }) { }

    /// <summary>Creates the question about the window; the caller shows it.</summary>
    /// <param name="text">The question.</param>
    /// <param name="answered">Called once the dialog has closed, with true to close.</param>
    internal CloseDialog(string text, Action<bool> answered)
        : this(Messages.Get(UiText.CloseWindowTitle), text, UiText.ButtonCloseWindow, answered) { }

    /// <summary>Creates another question; the caller shows it.</summary>
    /// <param name="title">The title.</param>
    /// <param name="text">The question.</param>
    /// <param name="accept">The button that accepts.</param>
    /// <param name="answered">Called once the dialog has closed, with true when the user accepted.</param>
    internal CloseDialog(string title, string text, UiText accept, Action<bool> answered)
    {
        InitializeComponent();
        Title = title;
        QuestionText.Text = text;
        CloseButton.Content = Messages.Get(accept);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        var close = false;
        CloseButton.Click += (_, _) =>
        {
            close = true;
            Close();
        };
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => CancelButton.Focus();
        Closed += (_, _) => answered(close);
    }
}
