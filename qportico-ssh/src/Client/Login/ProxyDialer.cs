using System.Text;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Connects through a proxy, which resolves the host's name. When the proxy wants a password, the connection is
/// closed, the user is asked, and it connects again. One flow uses it, for one login.
/// </summary>
/// <param name="proxy">The proxy.</param>
/// <param name="direct">Connects to it.</param>
/// <param name="questions">Asks for the password; the clock stands still meanwhile.</param>
/// <param name="timer">The login's clock.</param>
/// <param name="tls">Makes the connection to it secure where its kind says so.</param>
/// <param name="log">Learns why there is no connection.</param>
internal sealed class ProxyDialer(
    SshProxy proxy,
    IDialer direct,
    ISshQuestions questions,
    LoginTimer timer,
    TlsClient tls,
    IClientLog log
) : IDialer, IDisposable
{
    /// <summary>The most questions for a password in one login.</summary>
    internal const int MostAttempts = 3;

    /// <summary>
    /// The most times in one login that a proxy gets a new digest of the same password: one for each question and
    /// one for a second connection.
    /// </summary>
    internal const int MostStale = MostAttempts + 1;

    /// <summary>Kept for a second connection of the same login.</summary>
    private SecretText? _password;

    /// <summary>Set while the user has agreed only to a digest of <see cref="_password"/>.</summary>
    private DigestLogin? _digest;

    /// <summary>The hash of the first digest of this login; null before one.</summary>
    private DigestHash? _firstHash;
    private int _attempt;
    private int _stale;

    /// <inheritdoc/>
    /// <remarks>A question makes <paramref name="left"/> stale, so the login's clock is read each time.</remarks>
    public async Task<Dialed> DialAsync(
        string host,
        int port,
        TimeSpan left,
        CancellationToken cancel
    )
    {
        var destination = ProxyDestination.Of(host, port);
        while (true)
        {
            var (reply, stream) = await TryInTimeAsync(destination, cancel).ConfigureAwait(false);
            if (stream is not null)
            {
                if (reply.HasDamagedInfo)
                {
                    log.Warning(
                        $"The proxy {proxy} sent a damaged line after the login, without a proof that it knows "
                            + "the password. The connection goes on, as without the line"
                    );
                }
                return new Dialed(stream, $"{destination.Authority} through {proxy}", Peer: null);
            }
            switch (reply.Result)
            {
                case ProxyResult.WantsPassword:
                    if (!Renew(reply.Digest))
                    {
                        await AskAsync(reply, cancel).ConfigureAwait(false);
                    }
                    break;
                case ProxyResult.WantsOtherLogin:
                    throw Fail(
                        SshFailure.ProxyLoginUnsupported,
                        $"It takes only another login: {(reply.Text.Length > 0 ? reply.Text : "?")}",
                        reply
                    );
                default:
                    throw Fail(
                        SshFailure.ProxyRefused,
                        $"It does not connect to the host: {reply.Code} {reply.Text}",
                        reply
                    );
            }
        }
    }

    /// <summary>Clears the password.</summary>
    public void Dispose()
    {
        _password?.Dispose();
        _password = null;
    }

    /// <summary>
    /// Names the proxy when the time runs out: one of another kind can wait for more of the request without an end.
    /// </summary>
    private async Task<(ProxyReply Reply, Stream? Stream)> TryInTimeAsync(
        ProxyDestination destination,
        CancellationToken cancel
    )
    {
        try
        {
            return await TryAsync(destination, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (timer.Expired)
        {
            throw Fail(SshFailure.TimedOut, "It did not answer in time.", cause: e);
        }
    }

    /// <summary>Makes one connection and one request.</summary>
    /// <returns>The answer, and the stream when it is the host's now.</returns>
    private async Task<(ProxyReply Reply, Stream? Stream)> TryAsync(
        ProxyDestination destination,
        CancellationToken cancel
    )
    {
        var stream = await OpenAsync(cancel).ConfigureAwait(false);
        // A read need not support a cancel, and ends with the stream.
        var closing = cancel.Register(stream.Dispose);
        var isHosts = false;
        try
        {
            if (proxy.Kind == SshProxyKind.Https)
            {
#pragma warning disable CA2000 // The finally below disposes it, or the host's side of the login.
                stream = await tls.OpenAsync(stream, proxy.Host, cancel).ConfigureAwait(false);
#pragma warning restore CA2000
            }
            var talk = new ProxyStream(stream, cancel);
            var reply = await (
                proxy.Kind switch
                {
                    SshProxyKind.Http or SshProxyKind.Https => HttpProxy.ConnectAsync(
                        talk,
                        destination,
                        proxy.User,
                        _password,
                        _digest
                    ),
                    SshProxyKind.Socks5 => Socks5Proxy.ConnectAsync(
                        talk,
                        destination,
                        proxy.User,
                        _password
                    ),
                    _ => Socks4Proxy.ConnectAsync(talk, destination, proxy.User),
                }
            ).ConfigureAwait(false);
            isHosts = reply.Result == ProxyResult.Connected;
            return (reply, isHosts ? stream : null);
        }
        catch (TlsCertificateException e)
        {
            throw Fail(
                SshFailure.ProxyCertificateRefused,
                e.Message,
                cause: e,
                problems: e.Problems
            );
        }
        catch (Exception e)
            when (e
                    is ProtocolException
                        or ObjectDisposedException
                        or IOException
                        and not SshException
            )
        {
            cancel.ThrowIfCancellationRequested();
            throw e switch
            {
                ProxyProofException => Fail(SshFailure.ProxyNotProven, e.Message, cause: e),
                ProtocolException => Fail(SshFailure.ProxyNotUnderstood, e.Message, cause: e),
                _ => Fail(
                    SshFailure.ProxyRefused,
                    $"No answer: {ShownText.Of(e.Message)}",
                    cause: e
                ),
            };
        }
        finally
        {
            await closing.DisposeAsync().ConfigureAwait(false);
            if (!isHosts)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<Stream> OpenAsync(CancellationToken cancel)
    {
        try
        {
            var dialed = await direct
                .DialAsync(proxy.Host, proxy.Port, timer.Left, cancel)
                .ConfigureAwait(false);
            return dialed.Stream;
        }
        catch (SshException e)
        {
            throw Fail(SshFailure.ProxyUnreachable, e.Message, cause: e);
        }
    }

    /// <summary>Takes a new nonce when the proxy says that the last one was too old, without a question.</summary>
    /// <returns>False when the user has to be asked.</returns>
    private bool Renew(DigestChallenge? challenge)
    {
        if (challenge is null || _digest is null || !challenge.Renews(_digest.Challenge))
        {
            return false;
        }
        if (++_stale > MostStale)
        {
            throw Fail(SshFailure.ProxyLoginRefused, "It calls every login too old.");
        }
        _digest = new DigestLogin(challenge);
        return true;
    }

    /// <summary>Asks for the password, and says what becomes of it.</summary>
    /// <param name="reply">What the proxy wants.</param>
    /// <param name="cancel">Ends the question.</param>
    private async Task AskAsync(ProxyReply reply, CancellationToken cancel)
    {
        var challenge = reply.Digest;
        if (proxy.User is null)
        {
            throw Fail(
                SshFailure.ProxyLoginRefused,
                "It wants a login, and there is no user name."
            );
        }
        Dispose();
        if (_attempt == MostAttempts)
        {
            throw Fail(SshFailure.ProxyLoginRefused, "It did not accept the password.");
        }
        var login =
            challenge is not null && challenge.Hash != (_firstHash ?? challenge.Hash)
                ? SshProxyLogin.OtherDigest
            : challenge is not null ? SshProxyLogin.Digest
            : _firstHash is not null ? SshProxyLogin.PasswordAfterDigest
            : reply.HasUnusableDigest ? SshProxyLogin.PasswordBesideDigest
            : SshProxyLogin.Password;
        _firstHash ??= challenge?.Hash;
        _digest = challenge is null ? null : new DigestLogin(challenge);
        log.Information(
            $"The proxy {proxy} wants a password; it gets: {login}"
                + (challenge is null ? "" : $", {challenge.Hash}")
                + (reply.HasUnusableDigest ? ". Its offer of Digest cannot be used" : "")
        );
        _password = await questions
            .ProxyPasswordAsync(proxy, login, ++_attempt, cancel)
            .ConfigureAwait(false)
            ?? throw Fail(SshFailure.ProxyLoginRefused, "The user gave no password.");
        CheckLength(_password);
    }

    /// <summary>Refuses what cannot be sent, so that no proxy is said to have refused it.</summary>
    private void CheckLength(SecretText password)
    {
        var isSocks = proxy.Kind == SshProxyKind.Socks5;
        var most = isSocks ? Socks5Proxy.LongestPassword : HttpProxy.LongestPassword;
        var length = Encoding.UTF8.GetByteCount(password.Span);
        if (length <= most && !(isSocks && length == 0))
        {
            return;
        }
        Dispose();
        throw Fail(
            SshFailure.ProxyPasswordUnusable,
            "The password is empty or too long for it.",
            longest: most
        );
    }

    private SshException Fail(
        SshFailure failure,
        string why,
        ProxyReply? reply = null,
        Exception? cause = null,
        IReadOnlyList<SshProxyCertificateProblem>? problems = null,
        int? longest = null
    ) =>
        new(failure, $"The proxy {proxy}: {why}", cause)
        {
            Proxy = proxy,
            Limit = failure == SshFailure.TimedOut ? timer.Limit : null,
            ProxyCertificate = problems,
            LongestPassword = longest,
            ProxyAnswer = reply is null ? null : new SshProxyAnswer(reply.Code, reply.Text),
        };
}
