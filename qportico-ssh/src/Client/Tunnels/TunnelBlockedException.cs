namespace QPortico.Ssh.Client.Tunnels;

/// <summary>
/// The host still holds too many connections of a tunnel that have ended here, so it opens no more. The tunnel warns.
/// </summary>
/// <param name="held">Their number.</param>
internal sealed class TunnelBlockedException(int held) : IOException(Reason(held))
{
    internal static string Reason(int held) =>
        $"the host still holds {held} connections that have ended on this computer";
}
