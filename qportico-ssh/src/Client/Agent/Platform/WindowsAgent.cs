using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Principal;

namespace QPortico.Ssh.Client.Agent.Platform;

/// <summary>
/// An agent on a named pipe of this computer. Any account can make a pipe of a free name, so its owner
/// is checked before anything is sent.
/// </summary>
/// <param name="pipe">The name after <c>\\.\pipe\</c>.</param>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "OsTraits names a pipe only on Windows; tests elsewhere open none."
)]
internal sealed class WindowsAgent(string pipe) : IAgentEndpoint
{
    /// <summary>
    /// The wait for a pipe that is missing or busy. .NET cannot tell the two apart, and a login without an
    /// agent waits this long.
    /// </summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMilliseconds(200);

    public string Name => @"\\.\pipe\" + pipe;

    public async Task<Stream> OpenAsync(CancellationToken cancel)
    {
#pragma warning disable CA2000 // The caller owns it, or the catch below disposes it.
        // The other end may learn who we are, and not act as us.
        var stream = new NamedPipeClientStream(
            ".",
            pipe,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification
        );
#pragma warning restore CA2000
        try
        {
            await stream.ConnectAsync(_patience, cancel).ConfigureAwait(false);
            var owner = stream.GetAccessControl().GetOwner(typeof(SecurityIdentifier))?.Value;
            using var account = WindowsIdentity.GetCurrent();
            return IsTrusted(owner, account.User?.Value)
                ? stream
                : throw new IOException($"The pipe {Name} belongs to another account, {owner}.");
        }
        catch (Exception e)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            if (e is TimeoutException or UnauthorizedAccessException)
            {
                throw new IOException(e.Message, e);
            }
            throw;
        }
    }

    /// <summary>Whether an owner is the system, the administrators or this account.</summary>
    /// <param name="owner">The identifier of the pipe's owner.</param>
    /// <param name="account">That of this account.</param>
    internal static bool IsTrusted(string? owner, string? account) =>
        owner is not null && (owner is "S-1-5-18" or "S-1-5-32-544" || owner == account);
}
