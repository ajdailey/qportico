using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Kerberos;

/// <summary>The user's Kerberos tickets. A test plays them in place of the system.</summary>
internal interface IKerberos
{
    /// <summary>
    /// Starts a login to a host. Blocks its thread, for as long as the realm's server takes; it asks the user
    /// nothing.
    /// </summary>
    /// <param name="host">The host, in the form <see cref="HostService.NameOf"/> returns.</param>
    /// <returns>The login, which the caller disposes.</returns>
    /// <exception cref="IOException">There is no ticket, or none that can be used.</exception>
    IKerberosContext Open(string host);
}

/// <summary>One login by Kerberos. One flow uses it.</summary>
internal interface IKerberosContext : IDisposable
{
    /// <summary>The token for the host (RFC 4121 Sec 4.1). The context clears it.</summary>
    Secret Token { get; }

    /// <summary>Checks the host's token, and makes the code that binds the login to the connection.</summary>
    /// <param name="answer">The host's token.</param>
    /// <param name="message">What the code covers (RFC 4462 Sec 3.5).</param>
    /// <returns>The integrity code, which the caller disposes.</returns>
    /// <exception cref="IOException">The token does not prove that the host has the service's key.</exception>
    Secret Finish(ReadOnlySpan<byte> answer, ReadOnlySpan<byte> message);
}
