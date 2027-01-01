using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>What a login needs from the program. A test gives its own.</summary>
/// <param name="Workers">Unlock key files, and run signers and Kerberos.</param>
/// <param name="Log">Learns what the user needs to explain a failure.</param>
internal sealed record LoginParts(Workers Workers, IClientLog Log)
{
    /// <summary>The clock.</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Opens files and starts programs.</summary>
    internal OsTraits Os { get; init; } = OsTraits.Current;

    /// <summary>Makes the connection, to the proxy or first jump host where there is one; null takes the system's.</summary>
    internal IDialer? Dialer { get; init; }

    /// <summary>Makes the connection to an HTTPS proxy secure.</summary>
    internal TlsClient Tls { get; init; } = new();

    /// <summary>Finds agents in place of the user's; gets <see cref="SshAgentCredential.Address"/>.</summary>
    internal Func<string?, IReadOnlyList<IAgentEndpoint>>? FindAgents { get; init; }

    /// <summary>
    /// The unlocked keys that the hosts of one way share. Set by the login on the destination for those on its jump
    /// hosts; null for a login that starts a way.
    /// </summary>
    internal SharedKeys? Shared { get; init; }

    /// <summary>Makes what decides when new keys are due; null takes the usual limits.</summary>
    internal Func<RekeyPolicy>? NewKeys { get; init; }

    /// <summary>Has the user's Kerberos tickets.</summary>
    internal IKerberos Kerberos { get; init; } = new SystemKerberos();
}

/// <summary>
/// A connection on which the login has succeeded. Whoever gets it disposes it, and <see cref="Way"/>.
/// </summary>
/// <param name="Link">Carries the channels.</param>
/// <param name="Protection">What protects it.</param>
internal sealed record OpenLogin(MessageLink Link, SshProtection Protection) : IDisposable
{
    /// <summary>What the first key exchange agreed on; an agent learns it. Null only in a test.</summary>
    internal ExchangeResult? Exchange { get; init; }

    /// <summary>
    /// The connection to the jump host, or the program, that carries this one; null without one. Dispose it after the
    /// link.
    /// </summary>
    internal IAsyncDisposable? Way { get; set; }

    public void Dispose() => Link.Dispose();
}
