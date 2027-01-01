using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// The hosts behind the first one, as one program there has named them. An agent decides by them about keys that
/// are limited to a route. One for each channel, used by its flow alone.
/// </summary>
/// <param name="ownSession">The identifier of our connection, which no program can bind again.</param>
/// <param name="log">Learns when the route is lost.</param>
internal sealed class ForwardedRoute(ReadOnlyMemory<byte> ownSession, IClientLog? log = null)
{
    /// <summary>The most hosts behind the first one.</summary>
    internal const int MostHosts = 8;

    private readonly List<(HostBinding Binding, SshKeyName Name)> _hosts = [];

    /// <summary>
    /// True once a host was named that did not count. The <c>ssh</c> on the first host lets the programs behind it
    /// go on all the same, so nothing on this channel may use the agent any more: it would take them for programs
    /// of the host before.
    /// </summary>
    internal bool IsLost { get; private set; }

    /// <summary>
    /// The hosts the agent was passed on to, in order. Only the first one is named by the connected host: root on
    /// each of them can name others after it.
    /// </summary>
    internal IReadOnlyList<SshKeyName> Behind =>
        [.. _hosts.Where(each => each.Binding.IsForwarded).Select(each => each.Name)];

    /// <summary>The checked ones, in the order they came.</summary>
    internal IEnumerable<HostBinding> Hosts => _hosts.Select(each => each.Binding);

    /// <summary>See <see cref="IsLost"/>.</summary>
    internal void Lose()
    {
        IsLost = true;
        log?.Warning(
            "A program behind the host gets nothing of the agent: the next host is not known for certain"
        );
    }

    /// <summary>Adds the next host when it has signed the identifier of its connection.</summary>
    /// <returns>False when it does not count.</returns>
    internal bool TryAdd(HostBinding binding)
    {
        // A connection for a login does not carry the agent on, so it is the end of the route.
        if (
            _hosts is [.., { Binding.IsForwarded: false }]
            || _hosts.Count >= MostHosts
            || binding.SessionId.Span.SequenceEqual(ownSession.Span)
            || HostOf(binding.SessionId.Span) is not null
        )
        {
            return false;
        }
        try
        {
            var key = ReadHost(binding.HostKey.Span);
            var algorithm = new WireReader(binding.Signature.Span).ReadName();
            Signatures.Verify(key, algorithm, binding.SessionId.Span, binding.Signature.Span);
            _hosts.Add((binding, new SshKeyName(key.Type, key.Fingerprint)));
            return true;
        }
        catch (ProtocolException)
        {
            // The host gets the refusal every other request gets.
            return false;
        }
    }

    /// <summary>
    /// The key a program has named for a connection. Its owner has signed the identifier, which anyone can do with
    /// a key of his own.
    /// </summary>
    internal SshKeyName? HostOf(ReadOnlySpan<byte> session)
    {
        foreach (var (binding, name) in _hosts)
        {
            if (binding.SessionId.Span.SequenceEqual(session))
            {
                return name;
            }
        }
        return null;
    }

    /// <summary>Reads the key of a host, or the one a certificate is for.</summary>
    /// <exception cref="ProtocolException">It is damaged or of a type we do not use.</exception>
    internal static PublicKey ReadHost(ReadOnlySpan<byte> blob) =>
        Certificate.IsName(new WireReader(blob).ReadName())
            ? Certificate.Parse(blob).Key
                ?? throw new ProtocolException("The key of a host is of a type we do not use.")
            : PublicKey.Parse(blob);
}

/// <summary>What <c>session-bind@openssh.com</c> says about one connection.</summary>
/// <param name="HostKey">The key or certificate of the host.</param>
/// <param name="SessionId">The identifier of the connection.</param>
/// <param name="Signature">The host's signature over it.</param>
/// <param name="IsForwarded">Whether the agent is forwarded over it; else it is for a login.</param>
internal sealed record HostBinding(
    ReadOnlyMemory<byte> HostKey,
    ReadOnlyMemory<byte> SessionId,
    ReadOnlyMemory<byte> Signature,
    bool IsForwarded
);
