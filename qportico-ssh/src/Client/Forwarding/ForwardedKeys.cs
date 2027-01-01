using QPortico.Core.IO;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// The keys of the user's agents that a host may see. Each use opens an agent and closes it, so none is held for
/// a host. Every key is read here, and no answer of an agent is passed on as it came.
/// </summary>
/// <param name="setting">Which keys the host may see.</param>
/// <param name="find">Finds the agents, in their order.</param>
/// <param name="exchange">What an agent learns about the connection.</param>
/// <param name="os">Opens the file with the public key.</param>
/// <param name="time">The clock.</param>
/// <param name="log">Learns why keys are missing.</param>
internal sealed class ForwardedKeys(
    SshAgentForwarding setting,
    Func<IReadOnlyList<IAgentEndpoint>> find,
    ExchangeResult exchange,
    OsTraits os,
    TimeProvider time,
    IClientLog log
)
{
    /// <summary>What a program can say about the hosts behind the first one: nothing yet.</summary>
    internal ForwardedRoute NewRoute() => new(exchange.SessionId, log);

    /// <summary>Lists the keys, those of the first agent first. An agent that fails costs only its own.</summary>
    /// <exception cref="OperationCanceledException">Nobody waits any more.</exception>
    internal async Task<IReadOnlyList<ForwardedKey>> ListAsync(
        ForwardedRoute route,
        CancellationToken cancel
    )
    {
        string? only = null;
        if (
            setting.KeyFile is { } file
            && (only = await ReadAsync(file, cancel).ConfigureAwait(false)) is null
        )
        {
            return [];
        }
        var keys = new List<ForwardedKey>();
        foreach (var agent in find())
        {
            foreach (
                var (blob, comment) in await ListAsync(agent, route, cancel).ConfigureAwait(false)
            )
            {
                if (
                    Read(blob) is { } key
                    && (only is null || key.Pair == only)
                    && !keys.Exists(each => each.Key.Offered.Blob.Span.SequenceEqual(blob.Span))
                )
                {
                    keys.Add(new ForwardedKey(agent, key, comment));
                }
            }
        }
        return keys;
    }

    /// <summary>Signs. The user has agreed.</summary>
    /// <returns>The checked signature; null when the agent refuses or fails.</returns>
    /// <exception cref="OperationCanceledException">Nobody waits any more.</exception>
    internal async Task<byte[]?> SignAsync(
        ForwardedKey key,
        string algorithm,
        ReadOnlyMemory<byte> data,
        ForwardedRoute route,
        CancellationToken cancel
    )
    {
        try
        {
            using var agent = await OpenAsync(key.Agent, route, cancel).ConfigureAwait(false);
            var signature = await agent
                .SignAsync(key.Key.Offered.Blob, algorithm, data, cancel)
                .ConfigureAwait(false);
            if (signature is not null)
            {
                return key.Key.Check(algorithm, data.Span, signature, allowSha1: false);
            }
            log.Information("The agent refused to sign for the host");
        }
        catch (Exception e) when (e is IOException or ProtocolException)
        {
            log.Warning($"The agent did not sign for the host: {ShownText.Of(e.Message)}");
        }
        return null;
    }

    private async Task<IReadOnlyList<ListedKey>> ListAsync(
        IAgentEndpoint endpoint,
        ForwardedRoute route,
        CancellationToken cancel
    )
    {
        try
        {
            using var agent = await OpenAsync(endpoint, route, cancel).ConfigureAwait(false);
            return await agent.ListAsync(cancel).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            log.Warning($"The host gets no keys of an agent: {ShownText.Of(e.Message)}");
            return [];
        }
    }

    /// <summary>
    /// The agent learns that a program on the host asks. It then hides the keys the user has limited to other
    /// routes. The hosts behind this one follow only when it has taken ours, because the first one it takes is
    /// the start of the route. When it refuses one of them it would judge by a shorter route, so it is not used.
    /// </summary>
    private async Task<AgentClient> OpenAsync(
        IAgentEndpoint endpoint,
        ForwardedRoute route,
        CancellationToken cancel
    )
    {
        var agent = await AgentClient.OpenAsync(endpoint, time, cancel).ConfigureAwait(false);
        try
        {
            var isTaken = await agent
                .BindAsync(
                    exchange.Host.Blob,
                    exchange.SessionId,
                    exchange.Signature,
                    isForwarded: true,
                    cancel
                )
                .ConfigureAwait(false);
            // An agent that knows no hosts has no keys that depend on them.
            foreach (var host in isTaken ? route.Hosts : [])
            {
                if (
                    !await agent
                        .BindAsync(
                            host.HostKey,
                            host.SessionId,
                            host.Signature,
                            host.IsForwarded,
                            cancel
                        )
                        .ConfigureAwait(false)
                )
                {
                    throw new IOException("The agent does not take the route to the next host.");
                }
            }
            return agent;
        }
        catch
        {
            agent.Dispose();
            throw;
        }
    }

    /// <summary>Returns null for a key the user could not be asked about.</summary>
    private OutsideKey? Read(ReadOnlyMemory<byte> blob)
    {
        try
        {
            return OutsideKey.Read(blob, time.GetUtcNow());
        }
        catch (ProtocolException e)
        {
            log.Information($"The host does not see a key of the agent: {ShownText.Of(e.Message)}");
            return null;
        }
    }

    /// <summary>Reads the public key of the only key the host may use.</summary>
    /// <returns>What <see cref="OutsideKey.Pair"/> has for it; null when it cannot be read.</returns>
    private async Task<string?> ReadAsync(string file, CancellationToken cancel)
    {
        var path = PublicKeyFile.PathFor(file);
        try
        {
            using var content = await new SteadyFile(path, PublicKeyFile.Longest, os)
                .ReadAsync(cancel)
                .ConfigureAwait(false);
            var (_, blob) = PublicKeyFile.ReadLine(content.Memory.Span);
            return OutsideKey.Read(blob, time.GetUtcNow()).Pair;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or ProtocolException
            )
        {
            log.Warning(
                $"The host gets no key of the agent, {ShownText.Of(path)} cannot be read: "
                    + ShownText.Of(e.Message)
            );
            return null;
        }
    }
}

/// <summary>A key a host may see.</summary>
/// <param name="Agent">Holds it.</param>
/// <param name="Key">The key or certificate.</param>
/// <param name="Comment">The agent's name for it, cleaned.</param>
internal sealed record ForwardedKey(IAgentEndpoint Agent, OutsideKey Key, string Comment);
