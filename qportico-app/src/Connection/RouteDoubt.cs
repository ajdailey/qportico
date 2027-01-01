using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Connection;

/// <summary>
/// Lines of the configuration without an effect that could have changed the route: the plan can lead to another
/// computer than <c>ssh</c>. The user decides before anything is connected.
/// </summary>
/// <param name="Lines">The first of them, for all hosts of the route.</param>
/// <param name="More">How many more there are.</param>
/// <param name="Key">
/// Stands for these lines and the content of every file that was read, so an answer holds until one of them changes.
/// </param>
public sealed record RouteDoubt(IReadOnlyList<ConfigNote> Lines, int More, string Key)
{
    /// <summary>Finds those lines; null when there is none.</summary>
    /// <param name="notes">The lines without an effect.</param>
    /// <param name="more">How many more of them can change the route.</param>
    /// <param name="stamps">The <see cref="HostConfig.Stamp"/> of each host of the route.</param>
    internal static RouteDoubt? Find(
        IEnumerable<ConfigNote> notes,
        int more,
        IEnumerable<string> stamps
    )
    {
        ConfigNote[] lines = [.. notes.Where(note => note.MayChangeRoute)];
        if (lines.Length + more == 0)
        {
            return null;
        }
        var text = string.Join(
            '\n',
            // With the length, no name can look like two lines.
            lines
                .Select(line => $"{line.Source.Line} {line.Source.Path.Length} {line.Source.Path}")
                .Concat(stamps.Distinct())
                .Append($"{more}")
        );
        return new(lines, more, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    /// <summary>Returns the number of lines.</summary>
    public override string ToString() => $"{Lines.Count + More} lines";
}
