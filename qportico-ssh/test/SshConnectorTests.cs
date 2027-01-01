using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests;

/// <summary>A client the contract runs against.</summary>
/// <param name="Create">Makes its connector.</param>
/// <param name="Ciphers">The ciphers it offers.</param>
public sealed record Subject(Func<Workers, ISshConnector> Create, IReadOnlyList<string> Ciphers)
{
    /// <summary>The client of this module.</summary>
    internal static Subject Own { get; } =
        new(workers => new SshConnector(new TestLog(), workers), new Offers().Ciphers);
}

public sealed class HostKeyTests() : HostKeyContract(Subject.Own);

public sealed class LoginTests() : LoginContract(Subject.Own);

public sealed class KeyTests() : KeyContract(Subject.Own);

public sealed class ProtectionTests() : ProtectionContract(Subject.Own);

public sealed class ProgramTests() : ProgramContract(Subject.Own);

public sealed class ConnectionTests() : ConnectionContract(Subject.Own);

public sealed class TunnelTests() : TunnelContract(Subject.Own);
