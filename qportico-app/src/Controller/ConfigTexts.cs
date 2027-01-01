using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Controller;

/// <summary>What the user reads about the SSH configuration files. A value is never shown.</summary>
internal static class ConfigTexts
{
    /// <summary>The most lines a message names.</summary>
    internal const int MostNotes = 5;

    /// <summary>Says why there was no attempt.</summary>
    /// <param name="reason">Why.</param>
    /// <param name="destination">The host as typed.</param>
    internal static string Failure(PlanException reason, Destination destination)
    {
        var place = reason.Path is { } path ? Place(path, reason.Line) : "";
        return reason.Problem switch
        {
            PlanProblem.Refused => Messages.Format(
                UiText.ConfigRefused,
                destination,
                place,
                SessionTexts.Short(reason.Text ?? "")
            ),
            PlanProblem.CommandLine => Messages.Format(
                CommandTexts.Problem(reason.Command),
                destination,
                place
            ),
            PlanProblem.SavedHost => Messages.Format(
                reason.Flaws.HasFlag(HostFlaws.Kind) ? UiText.HostKindUnknown
                    : reason.Flaws == HostFlaws.Group ? UiText.HostGroupMissing
                    : UiText.HostEntryDamaged,
                destination
            ),
            PlanProblem.NotAllowed => Messages.Format(
                UiText.ConfigNotAllowed,
                destination,
                Lines(reason.Doubt!.Lines, reason.Doubt.More)
            ),
            _ => Messages.Format(
                reason.Config switch
                {
                    ConfigProblem.Damaged => UiText.ConfigDamaged,
                    ConfigProblem.ForeignOwner => UiText.ConfigForeignOwner,
                    ConfigProblem.OtherWriters => UiText.ConfigOtherWriters,
                    ConfigProblem.TooMuch => UiText.ConfigTooMuch,
                    _ => UiText.ConfigUnreadable,
                },
                destination,
                place
            ),
        };
    }

    /// <summary>
    /// Asks before the first connection. The lines stand apart, so that a keyword cannot look like a text of QPortico.
    /// </summary>
    internal static QuestionForm Form(RouteDoubt doubt, Destination destination) =>
        new(Messages.Get(UiText.AskRouteTitle), UiText.ButtonRouteAnyway, UiText.ButtonRouteStop)
        {
            Text = Messages.Format(UiText.AskRouteText, destination),
            Quote = Lines(doubt.Lines, doubt.More),
            Hint = Messages.Get(UiText.AskRouteHint),
            Default = QuestionDefault.Decline,
        };

    /// <summary>Names the lines without an effect; null when there is none.</summary>
    internal static string? Notes(LoginNotices notices) =>
        notices.ConfigNotes.Count + notices.MoreConfigNotes == 0
            ? null
            : Messages.Format(
                UiText.SessionConfigNotes,
                Lines(notices.ConfigNotes, notices.MoreConfigNotes)
            );

    /// <summary>Names the first lines and the number of the others.</summary>
    /// <param name="notes">The lines.</param>
    /// <param name="more">How many there are beside them.</param>
    private static string Lines(IReadOnlyList<ConfigNote> notes, int more)
    {
        var lines = notes
            .Take(MostNotes)
            .Select(note =>
                Messages.Format(
                    note.Kind switch
                    {
                        ConfigNoteKind.Unknown => UiText.ConfigNoteUnknown,
                        ConfigNoteKind.MatchCommand => UiText.ConfigNoteCommand,
                        ConfigNoteKind.MatchVersion => UiText.ConfigNoteVersion,
                        ConfigNoteKind.Unusable => UiText.ConfigNoteUnusable,
                        _ => UiText.ConfigNoteNotUsed,
                    },
                    Place(note.Source.Path, note.Source.Line),
                    note.Keyword
                )
            )
            .ToList();
        more += notes.Count - lines.Count;
        if (more > 0)
        {
            lines.Add(Messages.Format(UiText.ListMore, more));
        }
        return string.Join('\n', lines);
    }

    /// <summary>Names a line of a file, or the whole file for 0.</summary>
    internal static string Place(string path, int line) =>
        line == 0
            ? SessionTexts.CleanPath(path)
            : Messages.Format(UiText.ConfigPlace, SessionTexts.CleanPath(path), line);
}
