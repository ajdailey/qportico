using System.Net;
using System.Net.Security;
using System.Security.Principal;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Kerberos;

/// <summary>
/// The tickets of the user's session, through the system's Kerberos library. It uses no other mechanism, and
/// never passes the user's credentials on.
/// </summary>
internal sealed class SystemKerberos : IKerberos
{
    /// <summary>The most bytes of a token: it goes into one packet.</summary>
    internal const int LongestToken = 60_000;

    private const int _longestMic = 1_024;

    public IKerberosContext Open(string host)
    {
        var context = new Context(host);
        try
        {
            context.Start();
            return context;
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    private sealed class Context(string host) : IKerberosContext
    {
        private readonly NegotiateAuthentication _context = new(
            new NegotiateAuthenticationClientOptions
            {
                // "Negotiate" would fall back to NTLM.
                Package = "Kerberos",
                Credential = CredentialCache.DefaultNetworkCredentials,
                TargetName = HostService.TargetOf(host),
                RequiredProtectionLevel = ProtectionLevel.Sign,
                // RFC 4462 advises against it, and OpenSSH takes no login without it.
                RequireMutualAuthentication = true,
                // The next level, Delegation, would give the host the user's credentials.
                AllowedImpersonationLevel = TokenImpersonationLevel.Impersonation,
            }
        );

        private Secret? _token;

        public Secret Token => _token ?? throw new InvalidOperationException("There is no token.");

        internal void Start()
        {
            var made = _context.GetOutgoingBlob([], out var status);
            if (made is not null)
            {
                _token = Secret.Take(made);
            }
            if (
                _token is not { Length: > 0 }
                || status != NegotiateAuthenticationStatusCode.ContinueNeeded
            )
            {
                throw new IOException(
                    $"There is no ticket for {HostService.TargetOf(host)}: {status}"
                );
            }
            if (_token.Length > LongestToken)
            {
                throw new IOException(
                    $"The token has {_token.Length} bytes, too many for a packet."
                );
            }
            HostService.Check(_token.Span, host);
        }

        public Secret Finish(ReadOnlySpan<byte> answer, ReadOnlySpan<byte> message)
        {
            // An empty one would start another login.
            if (answer.IsEmpty)
            {
                throw new IOException("The host's token is empty.");
            }
            using var more = Secret.Take(_context.GetOutgoingBlob(answer, out var status) ?? []);
            if (
                status != NegotiateAuthenticationStatusCode.Completed
                || !_context.IsMutuallyAuthenticated
                || more.Length > 0
            )
            {
                throw new IOException($"The host's token is not accepted: {status}");
            }
            using var mic = new SecretWriter(_longestMic);
            _context.ComputeIntegrityCheck(message, mic);
            return new Secret(mic.Written);
        }

        public void Dispose()
        {
            _token?.Dispose();
            _context.Dispose();
        }
    }
}
