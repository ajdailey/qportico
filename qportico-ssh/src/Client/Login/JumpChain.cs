using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>Checks a target and the jump hosts on the route to it, before anything is connected.</summary>
internal static class JumpChain
{
    /// <summary>Walks from the destination to the first jump host.</summary>
    /// <exception cref="SshException">A host is on the route twice, or there are too many.</exception>
    /// <exception cref="ArgumentException">A target contradicts itself.</exception>
    /// <exception cref="NotSupportedException">This client does not know a kind of route.</exception>
    internal static void Check(SshTarget target)
    {
        var hosts = new SshRouteHosts(target.ToString());
        for (var next = target; next is not null; next = (next.Route as SshJump)?.Host)
        {
            hosts.Add(next);
            Offers.Create(next.Required, next.AllowWeak);
            if (next.Route is not (null or SshProxy or SshJump or SshProgram))
            {
                // A direct connection would show the local network where the user goes.
                throw new NotSupportedException($"This client has no {next.Route.GetType().Name}.");
            }
        }
    }
}
