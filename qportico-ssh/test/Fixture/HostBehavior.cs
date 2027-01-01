using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Algorithms;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>What a <see cref="ManagedHost"/> accepts.</summary>
internal sealed class HostBehavior
{
    /// <summary>The accepted password; null refuses every one.</summary>
    internal string? Password { get; init; }

    /// <summary>The accepted public keys in the SSH encoding.</summary>
    internal List<byte[]> Keys { get; } = [];

    /// <summary>The question asked before the login; null asks none.</summary>
    internal HostQuestion? Question { get; init; }

    /// <summary>The texts sent before the login.</summary>
    internal string[] Banners { get; init; } = [];

    /// <summary>Refuses shells and commands.</summary>
    internal bool RefusePrograms { get; init; }

    /// <summary>Refuses to listen for the client.</summary>
    internal bool RefuseListening { get; init; }

    /// <summary>
    /// Names that this host alone knows, with the loopback port behind each, whatever port the client asks for.
    /// </summary>
    internal Dictionary<string, int> Names { get; init; } = [];

    /// <summary>The only key exchange offered; null offers the usual ones.</summary>
    internal KeyExchangeAlgorithm? KeyExchange { get; init; }

    /// <summary>Offers everything the library has, also what it leaves out by itself.</summary>
    internal bool AllAlgorithms { get; init; }

    /// <summary>The bytes after which it asks for new keys; null for the library's value.</summary>
    internal int? NewKeysAfter { get; init; }

    /// <summary>The type of its key.</summary>
    internal PublicKeyAlgorithm KeyType { get; init; } = SshAlgorithms.PublicKey.ECDsaSha2Nistp256;
}

/// <summary>A question a host asks in a login.</summary>
internal sealed record HostQuestion(
    string Title,
    string Instruction,
    string Text,
    bool Secret,
    string Answer
);
