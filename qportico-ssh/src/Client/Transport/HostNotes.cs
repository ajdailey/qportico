using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Takes the messages that have no part in what goes on (RFC 4253 Sec 11). Used by the receive flow.
/// </summary>
/// <param name="log">Receives the host's text, cleaned.</param>
internal sealed class HostNotes(IClientLog log)
{
    /// <summary>The lines a host can cause in one connection, so that it cannot fill the log.</summary>
    internal const int MostLines = 100;

    private int _lines;

    /// <summary>Handles the message when it is one of these.</summary>
    /// <param name="payload">The message.</param>
    /// <param name="verified">
    /// Whether keys protect it. Before the first ones anyone in the middle can write it.
    /// </param>
    /// <returns>Whether it was.</returns>
    /// <exception cref="SshException">The host ends the connection.</exception>
    internal bool Take(ReadOnlySpan<byte> payload, bool verified)
    {
        switch (payload[0])
        {
            case MessageType.Disconnect:
                var end = Disconnect.Parse(payload);
                throw new SshException(
                    SshFailure.ConnectionLost,
                    (
                        verified
                            ? "The host ended the connection"
                            : "The connection was ended before it was protected, with a text that is"
                                + " not verified"
                    ) + $" ({end.Reason}): {Line(end.Description)}"
                );
            case MessageType.Debug:
                var note = DebugNote.Parse(payload);
                if (Counts())
                {
                    log.Debug($"The host says: {Line(note.Text)}");
                }
                return true;
            case MessageType.Unimplemented:
                var unknown = Unimplemented.Parse(payload);
                if (Counts())
                {
                    log.Debug($"The host does not know our message {unknown.Sequence}");
                }
                return true;
            case MessageType.Ignore:
                return true;
            default:
                return false;
        }
    }

    private bool Counts()
    {
        if (_lines == MostLines)
        {
            return false;
        }
        _lines++;
        if (_lines == MostLines)
        {
            log.Debug("The host sends many notes; no more of them are logged");
        }
        return true;
    }

    private static string Line(string text) => WireReader.CleanLine(text, WireLimits.Text);
}
