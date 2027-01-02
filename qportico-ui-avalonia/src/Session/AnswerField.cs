using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Session;

/// <summary>A field of a question: a <see cref="SecretField"/> or a text box.</summary>
/// <param name="Box">The control to type in.</param>
/// <param name="View">The control, with its notice below.</param>
/// <param name="Take">Hands the answer to the caller, who disposes it.</param>
/// <param name="Clear">Empties the field.</param>
/// <param name="Copy">Copies the selection; nothing for a secret.</param>
/// <param name="Paste">Pastes the clipboard.</param>
/// <param name="SelectAll">Selects the text.</param>
internal sealed record AnswerField(
    Control Box,
    Control View,
    Func<SecretText> Take,
    Action Clear,
    Action Copy,
    Action Paste,
    Action SelectAll
)
{
    /// <summary>Creates a field.</summary>
    /// <param name="field">What it is for.</param>
    internal static AnswerField Create(QuestionField field)
    {
        var made = field.Secret ? Hidden() : Open();
        AutomationProperties.SetName(made.Box, Mnemonics.Plain(field.Label));
        return made;
    }

    private static AnswerField Open()
    {
        var box = new TextBox();
        return new(
            box,
            box,
            () => new SecretText(box.Text),
            box.Clear,
            box.Copy,
            box.Paste,
            box.SelectAll
        );
    }

    private static AnswerField Hidden()
    {
        var texts = new SecretTexts(
            Messages.Get(UiText.SecretShow),
            Messages.Get(UiText.SecretPaste),
            Messages.Get(UiText.SecretShown),
            Messages.Get(UiText.SecretCapsLock)
        );
        var box = new SecretField { Texts = texts };
        var notice = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        };
        var area = new LiveArea { Child = notice };
        AutomationProperties.SetLiveSetting(notice, AutomationLiveSetting.Polite);
        box.Changed += (_, _) => Tell(null);
        box.CapsLockChanged += (_, _) => Tell(null);
        box.Refused += (_, e) =>
            Tell(
                e.Reason switch
                {
                    SecretRefusal.TooLong => Messages.Format(
                        UiText.SecretTooLong,
                        box.LargestLength
                    ),
                    SecretRefusal.SeveralLines => Messages.Get(UiText.SecretSeveralLines),
                    SecretRefusal.ControlCharacter => Messages.Get(UiText.SecretControlCharacter),
                    _ => Messages.Get(UiText.SecretClipboardFailed),
                }
            );
        return new(
            box,
            new StackPanel { Children = { box, area } },
            box.Take,
            box.Clear,
            () => { },
            () => _ = box.PasteAsync(),
            box.SelectAll
        );

        void Tell(string? refusal)
        {
            string?[] lines =
            [
                refusal,
                box.IsCapsLockOn ? texts.CapsLock : null,
                box.HasInvisible ? Messages.Get(UiText.SecretInvisible) : null,
            ];
            area.Show(notice, string.Join('\n', lines.Where(line => line is not null)));
        }
    }
}
