using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Controller;

/// <summary>
/// Chooses the lines of the configuration files that a session tells of: each once in a session, and one of the
/// computer's file only until the user has seen it anywhere. A line counts as told once it has shown. UI thread only.
/// </summary>
/// <param name="seen">Those of the computer's file.</param>
internal sealed class ConfigNotices(SeenNotes seen)
{
    private readonly HashSet<ConfigSource> _told = [];
    private bool _toldMore;

    /// <summary>Adds what is new in a plan.</summary>
    internal void Add(HostPlan plan, LoginNotices notices)
    {
        _toldMore &= plan.MoreNotes > 0;
        notices.AddConfigNotes(
            [
                .. plan.Notes.Where(note =>
                    note.ForUser
                    && !_told.Contains(note.Source)
                    && !(note.Once is { } once && seen.Contains(once))
                ),
            ],
            _toldMore ? 0 : plan.MoreNotes
        );
    }

    /// <summary>The user can see the message with the notices.</summary>
    internal void Shown(LoginNotices notices)
    {
        Tell(notices.ConfigNotes);
        _toldMore |= notices.MoreConfigNotes > 0;
    }

    /// <summary>The user has read the question about these lines, so the message leaves them out.</summary>
    internal void Read(RouteDoubt doubt, LoginNotices notices)
    {
        Tell(doubt.Lines);
        notices.AddConfigNotes(
            [.. notices.ConfigNotes.Except(doubt.Lines)],
            notices.MoreConfigNotes
        );
    }

    private void Tell(IReadOnlyList<ConfigNote> notes)
    {
        _told.UnionWith(notes.Select(note => note.Source));
        seen.Add(notes.Select(note => note.Once).OfType<string>());
    }
}
