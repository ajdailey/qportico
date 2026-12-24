using Avalonia.Controls;
using Avalonia.Input.Platform;
using QPortico.App.I18n;

namespace QPortico.Ui;

/// <summary>Read-only text with a Copy button: the log, the command-line options, licenses.</summary>
public sealed partial class TextWindow : Window
{
    /// <summary>Creates the window without text, for the designer.</summary>
    public TextWindow()
        : this("", "", atEnd: false) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="title">The window's title.</param>
    /// <param name="text">The text.</param>
    /// <param name="atEnd">True to show the end of the text first.</param>
    public TextWindow(string title, string text, bool atEnd)
    {
        InitializeComponent();
        Title = title;
        Body.Text = text;
        CopyButton.Content = Messages.Get(UiText.ButtonCopy);
        CloseButton.Content = Messages.Get(UiText.ButtonClose);
        CopyButton.Click += (_, _) => _ = Clipboard?.SetTextAsync(text);
        CloseButton.Click += (_, _) => Close();
        if (atEnd)
        {
            Opened += (_, _) => Body.CaretIndex = text.Length;
        }
    }
}
