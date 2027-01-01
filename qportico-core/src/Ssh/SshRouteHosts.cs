namespace QPortico.Core.Ssh;

/// <summary>
/// The hosts on the route to a destination, so that a loop ends while the route is built. Not safe for several threads.
/// </summary>
/// <param name="destination">The <see cref="SshTarget.Address"/> of its end, for the log. <see cref="Add"/> it too.</param>
public sealed class SshRouteHosts(string destination)
{
    private readonly HashSet<(string Host, int Port, string User)> _seen = [];

    /// <summary>Requires room for more hosts, before anything is done for them.</summary>
    /// <param name="hosts">How many.</param>
    /// <exception cref="SshException">There would be more than <see cref="SshJump.MostHosts"/>.</exception>
    public void RequireRoom(int hosts)
    {
        if (hosts > SshJump.MostHosts - _seen.Count)
        {
            throw new SshException(
                SshFailure.JumpLoop,
                $"The route to {destination} has more than {SshJump.MostHosts} hosts."
            );
        }
    }

    /// <summary>Adds a host.</summary>
    /// <param name="host">The destination or a jump host.</param>
    /// <exception cref="SshException">It is on the route already, or there are too many.</exception>
    public void Add(SshTarget host)
    {
        RequireRoom(1);
        // DNS ignores the case and a dot at the end.
        if (!_seen.Add((host.Host.TrimEnd('.').ToUpperInvariant(), host.Port, host.User)))
        {
            throw new SshException(
                SshFailure.JumpLoop,
                $"The route to {destination} has {host.Address} twice."
            )
            {
                JumpHost = host,
            };
        }
    }
}
