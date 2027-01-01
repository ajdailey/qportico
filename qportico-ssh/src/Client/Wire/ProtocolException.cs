namespace QPortico.Ssh.Client.Wire;

/// <summary>
/// The other side broke a rule of the protocol. The text names the rule for our log; it is never
/// sent to the host.
/// </summary>
internal class ProtocolException(string message, Exception? cause = null)
    : Exception(message, cause);
