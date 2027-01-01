using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The keys of the user's agents, one agent after the other. One login has one connection to each, which is
/// made when its first key is needed. An agent that fails costs only its own keys.
/// </summary>
/// <param name="find">Finds the agents, in their order.</param>
/// <param name="only">The only keys to offer; null for all.</param>
/// <param name="certificates">Go before the keys they are for, also when the agent does not have them.</param>
/// <param name="exchange">What the agent learns about the connection.</param>
/// <param name="questions">Watches the connection while the agent signs: it can ask the user.</param>
/// <param name="timer">The login's clock.</param>
/// <param name="time">The clock for the agent's answers.</param>
/// <param name="log">Learns why keys are skipped.</param>
internal sealed class AgentKeys(
    Func<IReadOnlyList<IAgentEndpoint>> find,
    NamedKeys? only,
    NamedCertificates certificates,
    ExchangeResult exchange,
    LoginQuestions questions,
    LoginTimer timer,
    TimeProvider time,
    IClientLog log
) : IKeySource, IDisposable
{
    private Queue<IAgentEndpoint>? _agents;
    private AgentClient? _agent;
    private Queue<OutsideKey> _keys = [];
    private OutsideKey? _offered;

    public async Task<OfferedKey?> OfferAsync()
    {
        if (_agents is null)
        {
            _agents = new(find());
            if (_agents.Count == 0)
            {
                log.Information("There is no agent");
            }
        }
        while (_keys.Count == 0 && _agents.TryDequeue(out var next))
        {
            _agent?.Dispose();
            _agent = null;
            _keys = await ListAsync(next).ConfigureAwait(false);
        }
        return _keys.TryDequeue(out _offered) ? _offered.Offered : null;
    }

    public async Task<byte[]?> SignAsync(string algorithm, ReadOnlyMemory<byte> data)
    {
        var key = _offered!;
        try
        {
            var signature = await questions
                .SignAsync(cancel => _agent!.SignAsync(key.AgentBlob, algorithm, data, cancel))
                .ConfigureAwait(false);
            if (signature is not null)
            {
                return key.Check(algorithm, data.Span, signature);
            }
            log.Information($"The agent refused to sign with a key of the type {key.Offered.Type}");
        }
        catch (ProtocolException e)
        {
            log.Warning($"The agent's signature is not used: {ShownText.Of(e.Message)}");
        }
        catch (IOException e)
        {
            Fail(e);
        }
        return null;
    }

    public void Release(bool refused) { }

    /// <summary>It never has a private key.</summary>
    public bool Rest() => false;

    public void Dispose() => _agent?.Dispose();

    private async Task<Queue<OutsideKey>> ListAsync(IAgentEndpoint endpoint)
    {
        var keys = new List<OutsideKey>();
        try
        {
            _agent = await AgentClient.OpenAsync(endpoint, time, timer.Token).ConfigureAwait(false);
            await _agent
                .BindAsync(
                    exchange.Host.Blob,
                    exchange.SessionId,
                    exchange.Signature,
                    isForwarded: false,
                    timer.Token
                )
                .ConfigureAwait(false);
            foreach (var (blob, _) in await _agent.ListAsync(timer.Token).ConfigureAwait(false))
            {
                try
                {
                    keys.Add(OutsideKey.Read(blob, time.GetUtcNow()));
                }
                catch (ProtocolException e)
                {
                    log.Information($"Skipped a key of the agent: {ShownText.Of(e.Message)}");
                }
            }
        }
        catch (IOException e)
        {
            Fail(e);
            return [];
        }
        if (only is not null)
        {
            var named = await only.PairsAsync().ConfigureAwait(false);
            var others = keys.RemoveAll(key => !named.Contains(key.Pair));
            log.Information($"{others} keys of the agent are not offered: no named file has them");
        }
        await CertifyAsync(keys).ConfigureAwait(false);
        // A certificate goes before the plain key of its pair: a host that knows only the authority would
        // count the plain one as a refusal.
        return new(
            keys.GroupBy(key => key.Pair)
                .SelectMany(pair => pair.OrderBy(key => !key.IsCertificate))
        );
    }

    /// <summary>Adds the certificates of the user's files. The agent signs with the plain key for them.</summary>
    private async Task CertifyAsync(List<OutsideKey> keys)
    {
        foreach (var plain in keys.Where(key => !key.IsCertificate).ToList())
        {
            foreach (
                var certificate in await certificates
                    .ForAsync(plain.Offered.Blob)
                    .ConfigureAwait(false)
            )
            {
                // KeyLogins drops one that the agent has too.
                keys.Add(plain.With(certificate));
            }
        }
    }

    /// <summary>Its connection is closed, so the keys that are left cannot sign.</summary>
    private void Fail(IOException e)
    {
        log.Warning($"The agent is not used: {ShownText.Of(e.Message)}");
        _keys.Clear();
    }
}
