using Microsoft.Extensions.Logging;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh;

/// <summary>Writes the lines of the client to the application's log.</summary>
internal sealed class ClientLog(ILogger log) : IClientLog
{
    public void Information(string text) => log.LogInformation("{Line}", text);

    public void Warning(string text) => log.LogWarning("{Line}", text);

    public void Debug(string text) => log.LogDebug("{Line}", text);
}
