namespace QPortico.Ssh.Client.Agent;

/// <summary>Where an SSH agent listens. Each kind of agent has one implementation.</summary>
internal interface IAgentEndpoint
{
    /// <summary>The address, for the log.</summary>
    string Name { get; }

    /// <summary>Connects to the agent. Nothing has been sent when it returns.</summary>
    /// <param name="cancel">Ends the attempt.</param>
    /// <returns>The connection, which the caller disposes.</returns>
    /// <exception cref="IOException">Nothing listens there, or what does is not to be trusted.</exception>
    Task<Stream> OpenAsync(CancellationToken cancel);
}
