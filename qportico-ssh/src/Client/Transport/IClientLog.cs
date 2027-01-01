namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Receives what the user can need to explain a failure. The client names no logging library; the
/// code that uses the client writes the lines to the application's log. No line holds a secret, and
/// the host's text is cleaned.
/// </summary>
internal interface IClientLog
{
    void Information(string text);

    void Warning(string text);

    /// <summary>A line that only a search for a fault needs; a host can cause many of them.</summary>
    void Debug(string text);
}
