using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>Makes the key source of each agent credential of a login, and closes their connections.</summary>
/// <param name="certificates">The certificates that go before an agent's keys.</param>
/// <param name="exchange">What an agent learns about the connection.</param>
/// <param name="questions">Watches the connection while an agent signs.</param>
/// <param name="timer">The login's clock.</param>
/// <param name="parts">What the login needs from the program.</param>
internal sealed class AgentLogins(
    NamedCertificates certificates,
    ExchangeResult exchange,
    LoginQuestions questions,
    LoginTimer timer,
    LoginParts parts
) : IDisposable
{
    private readonly List<AgentKeys> _made = [];

    internal AgentKeys Create(SshAgentCredential credential)
    {
        var only = credential.Only is { } paths
            ? new NamedKeys(paths, certificates, parts.Os, timer, parts.Log)
            : null;
        var keys = new AgentKeys(
            () =>
                parts.FindAgents is { } find
                    ? find(credential.Address)
                    : AgentEndpoint.Find(credential.Address, parts.Os, parts.Log),
            only,
            certificates,
            exchange,
            questions,
            timer,
            parts.Time,
            parts.Log
        );
        _made.Add(keys);
        return keys;
    }

    public void Dispose() => _made.ForEach(keys => keys.Dispose());
}
