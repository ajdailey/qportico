using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Security;

namespace QPortico.App.Controller;

/// <summary>
/// Shows the questions of a session one at a time. The user's own question about a paste goes before one that comes
/// unasked, which waits behind it. Runs on the UI thread.
/// </summary>
/// <param name="view">The session's tab.</param>
/// <param name="clock">Measures the time to read an unasked question.</param>
/// <param name="changed">Called when a question came or went.</param>
internal sealed class QuestionDesk(ISessionView view, TimeProvider clock, Action changed)
{
    private Entry? _shown;

    /// <summary>Waits until the user has answered the question about a paste.</summary>
    private Entry? _next;

    /// <summary>Whether a question shows that came unasked, and so has not taken the focus.</summary>
    internal bool HasUnasked => _shown?.Question is AgentUseQuestion;

    /// <summary>Whether text can be pasted: a host must not hold that up with its questions.</summary>
    internal bool TakesPaste => _shown is null || HasUnasked;

    /// <summary>Shows a question.</summary>
    /// <param name="question">The question.</param>
    /// <param name="form">What the tab shows.</param>
    /// <param name="answered">Takes the answers, or null, once the question is gone.</param>
    /// <param name="alternative">Called for the second button that goes on.</param>
    internal void Ask(
        SessionQuestion question,
        QuestionForm form,
        Action<IReadOnlyList<SecretText>?> answered,
        Action alternative
    )
    {
        var entry = new Entry(question, form, answered, alternative);
        if (_shown?.Question is PasteQuestion)
        {
            // The host picks the moment: it must not take the place of a question the user reads.
            _next = entry;
            view.SetAttention(!view.IsShown);
            return;
        }
        Show(entry);
    }

    /// <summary>Asks about a paste. A question that came unasked shows again after it.</summary>
    /// <param name="form">What the tab shows.</param>
    /// <param name="accepted">Called when the user wants to paste.</param>
    internal void AskPaste(QuestionForm form, Action accepted)
    {
        if (!TakesPaste)
        {
            return;
        }
        _next = _shown;
        var question = new PasteQuestion();
        Show(
            new Entry(
                question,
                form,
                answers =>
                {
                    Settle(question);
                    if (answers is not null)
                    {
                        accepted();
                    }
                },
                () => { }
            )
        );
    }

    /// <summary>Takes a question away that was answered or that nobody asks any longer.</summary>
    internal void Settle(SessionQuestion question)
    {
        if (question == _next?.Question)
        {
            _next = null;
        }
        if (question == _shown?.Question)
        {
            var next = _next;
            End();
            if (next is not null)
            {
                Show(next);
            }
        }
    }

    /// <summary>Takes every question away.</summary>
    internal void End()
    {
        _next = null;
        if (_shown is not null)
        {
            _shown = null;
            view.EndQuestion();
            changed();
        }
    }

    /// <summary>
    /// Moves the focus into the question that came unasked. The time to read it starts again, so that a key that
    /// is held or was typed for the terminal cannot allow anything.
    /// </summary>
    internal void Enter()
    {
        if (_shown?.Question is AgentUseQuestion question)
        {
            question.Restart(clock);
            view.FocusQuestion();
        }
    }

    /// <summary>
    /// The user can see the question that came unasked from now on, or cannot any more. No yes counts before a
    /// second of seeing it: the host picks the moment, which can be one when the user looks elsewhere.
    /// </summary>
    internal void See(bool isSeen) =>
        (_shown?.Question as AgentUseQuestion)?.See(isSeen ? clock : null);

    private void Show(Entry entry)
    {
        _shown = entry;
        view.SetAttention(!view.IsShown);
        view.Ask(entry.Form, entry.Answered, entry.Alternative);
        changed();
    }

    private sealed record Entry(
        SessionQuestion Question,
        QuestionForm Form,
        Action<IReadOnlyList<SecretText>?> Answered,
        Action Alternative
    );

    private sealed class PasteQuestion : SessionQuestion;
}
