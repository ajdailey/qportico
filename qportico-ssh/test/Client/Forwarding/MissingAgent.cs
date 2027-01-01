using QPortico.Ssh.Client.Agent;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>An agent that is not there.</summary>
internal sealed class MissingAgent : IAgentEndpoint
{
    public string Name => "missing";

    public Task<Stream> OpenAsync(CancellationToken cancel) =>
        throw new FileNotFoundException("mock");
}
