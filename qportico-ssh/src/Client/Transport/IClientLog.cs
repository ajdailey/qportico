namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Receives what the user can need to explain a failure. The client names no logging library; the
/// code that uses the client writes the lines to the application's log. The client
/// writes no secret, and the host's text is cleaned. <see cref="Login.ProgramErrors"/> masks the line of a
/// <c>ProxyCommand</c> in what its program writes; a value that a script changes or quotes in parts can still pass.
/// </summary>
internal interface IClientLog
{
    void Information(string text);

    void Warning(string text);

    /// <summary>A line that only a search for a fault needs; a host can cause many of them.</summary>
    void Debug(string text);
}
