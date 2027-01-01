namespace QPortico.Core.Ssh;

/// <summary>
/// What makes the connection to a host in place of this computer: an <see cref="SshProxy"/>, an
/// <see cref="SshJump"/> or an <see cref="SshProgram"/>. A client refuses a kind it does not have, because a direct
/// connection would show the local network where the user goes.
/// </summary>
public abstract record SshRoute;

/// <summary>
/// Another SSH host that makes the connection. It looks up the host's name, and learns name and port. The login there
/// is one of its own: key check, user, credentials, algorithms, time and route come from <see cref="Host"/> alone.
/// </summary>
/// <param name="Host">
/// The jump host. Its <see cref="SshTarget.AgentForwarding"/>, <see cref="SshTarget.Variables"/> and
/// <see cref="SshTarget.StartCommand"/> have no effect: no program runs there.
/// </param>
public sealed record SshJump(SshTarget Host) : SshRoute
{
    /// <summary>
    /// The most hosts on one way, the destination included. A longer way, or one with the same host, port and user
    /// twice, ends with <see cref="SshFailure.JumpLoop"/> before any connection.
    /// </summary>
    public const int MostHosts = 8;
}
