using Microsoft.Extensions.Logging;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh;

/// <summary>Writes the lines of a connection to the application's log, without the names of users.</summary>
/// <param name="log">The application's log.</param>
/// <param name="target">The host. The lines about its jump hosts come here too.</param>
internal sealed class ClientLog(ILogger log, SshTarget target) : IClientLog
{
    private readonly UserNameMask _mask = target.MaskForLog();

    public void Information(string text) => log.LogInformation("{Line}", _mask.Apply(text));

    public void Warning(string text) => log.LogWarning("{Line}", _mask.Apply(text));

    public void Debug(string text) => log.LogDebug("{Line}", _mask.Apply(text));
}
