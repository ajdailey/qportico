using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Connects to a host up to the point where its key is trusted. Nothing about the user is sent.
/// </summary>
/// <param name="target">The host.</param>
/// <param name="parts">What it needs from the program.</param>
/// <param name="decision">Decides on the host's key.</param>
/// <param name="timer">Bounds all connections together.</param>
/// <param name="dialer">Makes the connection.</param>
internal sealed class HostConnector(
    SshTarget target,
    LoginParts parts,
    HostKeyDecision decision,
    LoginTimer timer,
    IDialer dialer
)
{
    /// <summary>
    /// Connects. When the host's key has changed and an authority is known that the host was not asked about,
    /// connects once more for a certificate; without a valid one the first failure stands.
    /// </summary>
    internal async Task<TrustedHost> ConnectAsync()
    {
        try
        {
            var offers = await decision.OfferAsync(timer.Token).ConfigureAwait(false);
            return await OpenAsync(offers, decision.DecideAsync).ConfigureAwait(false);
        }
        catch (SshException) when (decision.CanAskForCertificate)
        {
            if (await CertifyAsync().ConfigureAwait(false) is { } host)
            {
                return host;
            }
            throw;
        }
    }

    /// <summary>Returns null for every failure: the key is a changed one then, whatever went wrong here.</summary>
    private async Task<TrustedHost?> CertifyAsync()
    {
        parts.Log.Information("The host's key has changed. Connects once more for a certificate");
        try
        {
            var offers = await decision
                .OfferAsync(timer.Token, certificatesFirst: true)
                .ConfigureAwait(false);
            return await OpenAsync(offers, decision.DecideByCertificateAsync).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            parts.Log.Warning($"No certificate vouches for the new key: {ShownText.Of(e.Message)}");
            return null;
        }
    }

    private async Task<TrustedHost> OpenAsync(
        Offers offers,
        Func<HostIdentity, CancellationToken, Task> decide
    )
    {
        timer.Token.ThrowIfCancellationRequested();
        var dialed = await dialer
            .DialAsync(target.Host, target.Port, timer.Left, timer.Token)
            .ConfigureAwait(false);
        var stream = dialed.Stream;
        MessageLink? link = null;
        // A read need not support a cancel, and ends with the stream.
        var closing = timer.Token.Register(stream.Dispose);
        try
        {
            parts.Log.Information($"Connected to {dialed.Route}");
            var versions = await Identification
                .ExchangeAsync(stream, parts.Log, timer.Token)
                .ConfigureAwait(false);
#pragma warning disable CA2000 // The trusted host owns it, or the catch below disposes it.
            link = new MessageLink(
                stream,
                versions,
                offers,
                parts.Log,
                parts.Time,
                parts.NewKeys?.Invoke()
            );
#pragma warning restore CA2000
            var exchange = await link.ExchangeAsync(decide, timer.Token).ConfigureAwait(false);
            return new TrustedHost(stream, link, exchange, closing);
        }
        catch
        {
            await closing.DisposeAsync().ConfigureAwait(false);
            link?.Dispose();
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>A connection to a host whose key is trusted. The login's clock still closes it.</summary>
/// <param name="stream">Carries the bytes.</param>
/// <param name="link">The link over it.</param>
/// <param name="exchange">What the key exchange agreed on.</param>
/// <param name="closing">Closes the stream when the time is up.</param>
internal sealed class TrustedHost(
    Stream stream,
    MessageLink link,
    ExchangeResult exchange,
    CancellationTokenRegistration closing
)
{
    internal MessageLink Link => link;

    internal ExchangeResult Exchange => exchange;

    /// <summary>From here on the clock does not close the connection. Whoever has the link disposes it.</summary>
    internal ValueTask KeepAsync() => closing.DisposeAsync();

    /// <summary>Ends the connection.</summary>
    internal async ValueTask CloseAsync()
    {
        await closing.DisposeAsync().ConfigureAwait(false);
        link.Dispose();
        await stream.DisposeAsync().ConfigureAwait(false);
    }
}
