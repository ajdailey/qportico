using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>What the user reads about the program of a <c>ProxyCommand</c>. Only the question shows its line.</summary>
internal static class CommandTexts
{
    /// <summary>The most characters of the program's errors in a message. The log has more.</summary>
    private const int _longestErrors = 500;

    /// <summary>
    /// Asks before the start. The line and what starts stand apart from each other, so that neither can look like the
    /// other. Both are whole.
    /// </summary>
    internal static QuestionForm Form(SshProgram program, Destination destination) =>
        new(
            Messages.Get(UiText.AskProgramTitle),
            UiText.ButtonProgramOnce,
            UiText.ButtonProgramRefuse
        )
        {
            Text = Messages.Format(
                UiText.AskProgramText,
                destination,
                ConfigTexts.Place(program.Source.Path, program.Source.Line)
            ),
            QuoteLabel = Messages.Get(UiText.AskProgramLine),
            Quote = HostText.Reveal(program.Line),
            SecondQuoteLabel = Messages.Get(UiText.AskProgramStart),
            SecondQuote = string.Join(' ', program.Arguments.Prepend(program.Path).Select(Word)),
            Hint = Messages.Get(UiText.AskProgramHint),
            Alternative = UiText.ButtonProgramAlways,
            Default = QuestionDefault.Decline,
        };

    /// <summary>Puts a word in quotation marks when its limits would not show.</summary>
    private static string Word(string word)
    {
        var shown = HostText.Reveal(word);
        return shown.Length == 0 || shown.AsSpan().ContainsAny(" \"'\\")
            ? HostText.Quote(shown)
            : shown;
    }

    /// <summary>Says why a line cannot run.</summary>
    internal static UiText Problem(ProxyCommandProblem? problem) =>
        problem switch
        {
            ProxyCommandProblem.NeedsShell => UiText.CommandNeedsShell,
            ProxyCommandProblem.Unfinished => UiText.CommandUnfinished,
            ProxyCommandProblem.NoProgram => UiText.CommandNoProgram,
            ProxyCommandProblem.UnsafeValue => UiText.CommandUnsafeValue,
            ProxyCommandProblem.TooLong => UiText.CommandTooLong,
            ProxyCommandProblem.NotFound => UiText.CommandNotFound,
            ProxyCommandProblem.BatchFile => UiText.CommandBatchFile,
            _ => UiText.CommandDamaged,
        };

    /// <summary>Says why the program made no connection; null for any other failure.</summary>
    /// <param name="reason">The failure.</param>
    /// <param name="destination">The host it connects to.</param>
    internal static string? Failure(SshException reason, Destination destination) =>
        reason.Failure switch
        {
            SshFailure.ProgramNotAllowed => Messages.Format(
                UiText.FailureProgramNotAllowed,
                destination
            ),
            SshFailure.ProgramNotStarted => Messages.Format(
                UiText.FailureProgramNotStarted,
                destination
            ),
            SshFailure.ProgramEnded => Messages.Format(
                UiText.FailureProgramEnded,
                destination,
                reason.ProgramExit switch
                {
                    { Signal: { } signal } => Messages.Format(UiText.ProgramSignal, signal),
                    { Status: var status } => Messages.Format(UiText.ProgramStatus, status),
                    null => Messages.Get(UiText.ProgramExitUnknown),
                }
            ),
            _ => null,
        };

    /// <summary>The program ended during the session.</summary>
    internal static string Lost(SshException reason, Destination destination)
    {
        var host = reason.JumpHost;
        var text = Failure(reason, host is null ? destination : Destination.Of(host));
        var role = host is null ? "" : "\n" + JumpTexts.Role(host, destination);
        return text + role + Errors(reason);
    }

    /// <summary>
    /// The end of what the program wrote as errors, on lines of its own and marked as not QPortico's; empty without any.
    /// </summary>
    internal static string Errors(SshException reason)
    {
        var text = reason.ProgramErrors ?? "";
        var isCut = text.Length > _longestErrors;
        var clean = HostText.Clean(
            isCut ? text[^_longestErrors..] : text,
            new(_longestErrors, Lines: true)
        );
        return clean.Length == 0
            ? ""
            : "\n"
                + Messages.Format(
                    UiText.ProgramErrors,
                    HostText.Quote(isCut ? "..." + clean : clean)
                );
    }
}
