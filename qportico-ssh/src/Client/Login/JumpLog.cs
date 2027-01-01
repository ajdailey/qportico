using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>Marks the lines about a jump host, which otherwise read as if they were about the destination.</summary>
internal sealed class JumpLog : IClientLog
{
    private readonly IClientLog _log;
    private readonly string _mark;

    /// <summary>Makes the log of a jump host.</summary>
    /// <param name="log">The log of the host behind it.</param>
    /// <param name="host">The jump host.</param>
    internal JumpLog(IClientLog log, SshTarget host)
    {
        // One mark is enough: a chain has every host once.
        _log = log is JumpLog behind ? behind._log : log;
        _mark = $"Jump host {ShownText.Of(host.ToString())}: ";
    }

    public void Information(string text) => _log.Information(_mark + text);

    public void Warning(string text) => _log.Warning(_mark + text);

    public void Debug(string text) => _log.Debug(_mark + text);
}
