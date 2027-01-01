using Microsoft.Extensions.Logging;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh;

/// <summary>Opens SSH connections. Callable from any thread.</summary>
/// <param name="log">Receives connection events; no secret.</param>
/// <param name="workers">Run the login's slow parts, the connection and its tunnels.</param>
public sealed class SshConnector(ILogger log, Workers workers) : ISshConnector
{
    /// <summary>The clock of a connection made after it was set.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>Opens files and starts programs.</summary>
    internal OsTraits Os { get; init; } = OsTraits.Current;

    /// <summary>Makes the connection to an HTTPS proxy secure.</summary>
    internal TlsClient Tls { get; init; } = new();

    /// <summary>Makes what decides when new keys are due; null takes the usual limits.</summary>
    internal Func<RekeyPolicy>? NewKeys { get; init; }

    /// <inheritdoc/>
    public async Task<ISshConnection> ConnectAsync(
        SshTarget target,
        ISshQuestions questions,
        CancellationToken cancel
    )
    {
        var time = Time;
        var lines = new ClientLog(log, target);
        var parts = new LoginParts(workers, lines)
        {
            Time = time,
            Os = Os,
            Tls = Tls,
            NewKeys = NewKeys,
        };
        var login = await new LoginAttempt(target, questions, parts)
            .RunAsync(cancel)
            .ConfigureAwait(false);
        return Connection.Start(
            login,
            target,
            lines,
            workers,
            time,
            agent: new AgentAccess(questions) { Os = Os }
        );
    }
}
