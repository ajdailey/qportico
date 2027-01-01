using System.Diagnostics;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Connects to a host and logs in: <see cref="HostConnector"/> up to a trusted key, then the credentials. It wires
/// the parts and turns every failure into the caller's.
/// </summary>
/// <param name="target">The host, the user and the credentials.</param>
/// <param name="questions">Asks the user.</param>
/// <param name="parts">What it needs from the program.</param>
internal sealed class LoginAttempt(SshTarget target, ISshQuestions questions, LoginParts parts)
{
    /// <summary>The keys that the hosts of the way share, this one among them.</summary>
    private SharedKeys? _shared = parts.Shared;

    /// <summary>What the program that connects wrote as errors, once the login has failed.</summary>
    private string _programErrors = "";

    /// <summary>Runs the login. Every secret is cleared when it ends, whichever way.</summary>
    /// <returns>The connection, which the caller disposes.</returns>
    /// <exception cref="SshException">It failed.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled.</exception>
    /// <exception cref="ArgumentException">The target contradicts itself.</exception>
    internal async Task<OpenLogin> RunAsync(CancellationToken cancel)
    {
        // The caller can be the UI thread, and a known-hosts file is long.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancel.ThrowIfCancellationRequested();
        JumpChain.Check(target);
        // Cleared when the whole way is connected: a login on a jump host uses those of the destination's.
        using var own = parts.Shared is null ? new SharedKeys(target) : null;
        _shared ??= own;
        using var timer = new LoginTimer(target.Timeout, parts.Time, cancel);
        try
        {
            return await ConnectAsync(timer).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            cancel.ThrowIfCancellationRequested();
            var reason = Explain(e, timer);
            if (_programErrors.Length > 0)
            {
                reason = reason.WithProgramErrors(_programErrors);
            }
            if (reason == e)
            {
                throw;
            }
            throw reason;
        }
    }

    private async Task<OpenLogin> ConnectAsync(LoginTimer timer)
    {
        var asked = new LoginQuestions(questions, timer);
        var decision = new HostKeyDecision(target, asked, parts.Log, parts.Os, parts.Time)
        {
            Login = timer.Token,
        };
        IDialer direct = parts.Dialer
            ?? new Dialer(parts.Log, parts.Time) { Family = target.AddressFamily };
        switch (target.Route)
        {
            case null:
                return await ConnectAsync(direct, asked, decision, timer).ConfigureAwait(false);
            case SshProxy named:
                using (
                    var proxy = new ProxyDialer(named, direct, asked, timer, parts.Tls, parts.Log)
                )
                {
                    return await ConnectAsync(proxy, asked, decision, timer, proxy.Dispose)
                        .ConfigureAwait(false);
                }
            case SshJump { Host: var host }:
                var jump = new JumpDialer(host, questions, timer, parts with { Shared = _shared });
                try
                {
                    var login = await ConnectAsync(jump, asked, decision, timer)
                        .ConfigureAwait(false);
                    login.Way = jump;
                    return login;
                }
                catch
                {
                    await jump.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            case SshProgram named:
                var program = new ProgramDialer(named, target, asked, parts);
                try
                {
                    var login = await ConnectAsync(program, asked, decision, timer)
                        .ConfigureAwait(false);
                    login.Way = program;
                    return login;
                }
                catch
                {
                    await program.DisposeAsync().ConfigureAwait(false);
                    _programErrors = program.Errors;
                    throw;
                }
            default:
                throw new UnreachableException("JumpChain has let an unknown route through.");
        }
    }

    /// <summary>Connects through a dialer and logs in.</summary>
    /// <param name="dialer">Makes the connection.</param>
    /// <param name="asked">Asks the user.</param>
    /// <param name="decision">Decides on the host's key.</param>
    /// <param name="timer">The login's clock.</param>
    /// <param name="trusted">Called once the host's key is trusted: the dialer connects no more.</param>
    private async Task<OpenLogin> ConnectAsync(
        IDialer dialer,
        LoginQuestions asked,
        HostKeyDecision decision,
        LoginTimer timer,
        Action? trusted = null
    )
    {
        var host = await new HostConnector(target, parts, decision, timer, dialer)
            .ConnectAsync()
            .ConfigureAwait(false);
        trusted?.Invoke();
        try
        {
            asked.Link = host.Link;
            if (decision.Replacement is { } certificate)
            {
                asked.WarnHostKeyReplaced(certificate);
            }
            var weak = await LogInAsync(host.Link, host.Exchange, asked, timer)
                .ConfigureAwait(false);
            _shared?.LoggedIn(target);
            await host.KeepAsync().ConfigureAwait(false);
            timer.Token.ThrowIfCancellationRequested();
            host.Link.LoggedIn();
            return new OpenLogin(host.Link, Describe(host.Exchange, decision.Certificate, weak))
            {
                Exchange = host.Exchange,
            };
        }
        catch
        {
            await host.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Tries the credentials in their order until the host lets the user in.</summary>
    /// <returns>The weak algorithms the host accepted a signature by.</returns>
    private async Task<IReadOnlyCollection<string>> LogInAsync(
        MessageLink link,
        ExchangeResult exchange,
        LoginQuestions asked,
        LoginTimer timer
    )
    {
        var dialog = new LoginDialog(link, target.User, questions, parts.Log, timer.Token);
        var shared = new KeyLogins(exchange.SessionId, exchange.Host.Blob, target.AllowWeak);
        using var ring = new KeyRing();
        var certificates = new NamedCertificates(target.Certificates, parts.Os, timer, parts.Log);
        using var agents = new AgentLogins(certificates, exchange, asked, timer, parts);
        try
        {
            if (await dialog.StartAsync().ConfigureAwait(false))
            {
                return [];
            }
            var methods = target.Credentials.Select(Create).ToList();
            while (methods.Find(IsNext) is { } method)
            {
                foreach (var other in methods.OfType<PublicKeyLogin>().Where(m => m != method))
                {
                    other.Rest();
                }
                if (await method.TryAsync().ConfigureAwait(false))
                {
                    foreach (var name in shared.Weak)
                    {
                        parts.Log.Warning(
                            $"In use although weak: {SshAlgorithmKind.LoginSignature} {name}"
                        );
                    }
                    return shared.Weak;
                }
            }
            throw dialog.Refusal(shared.Mismatch);
        }
        catch (Exception e) when (!timer.Token.IsCancellationRequested)
        {
            // The end of the connection during a question can arrive as a cancel.
            var cause = e is OperationCanceledException { InnerException: IOException end }
                ? end
                : e;
            var reason = await dialog.ExplainAsync(cause).ConfigureAwait(false);
            if (reason == e)
            {
                throw;
            }
            throw reason;
        }

        // From the top each time: a part of the login that succeeded can make an earlier one possible.
        bool IsNext(ILoginMethod method) => !method.Spent && dialog.Methods.Contains(method.Name);

        ILoginMethod Create(SshCredential credential) =>
            credential switch
            {
                SshAgentCredential agent => ByKey(agents.Create(agent)),
                SshKeyFileCredential file => ByKey(
                    new FileKeys(
                        new Keys.KeyFile(
                            file.Path,
                            asked,
                            timer,
                            parts.Workers,
                            ring,
                            parts.Log,
                            parts.Os
                        )
                        {
                            Shared = _shared,
                        },
                        ring,
                        certificates,
                        parts.Log
                    )
                ),
                SshSignerCredential signer => ByKey(new SignerKeys(signer.Signer, asked, parts)),
                SshKerberosCredential kerberos => new KerberosLogin(
                    target.Host,
                    dialog,
                    exchange.SessionId,
                    asked,
                    parts,
                    timer.Token
                )
                {
                    IsOff = target.Route is not null && !kerberos.AllowWithRoute,
                },
                SshInteractiveCredential => new InteractiveLogin(dialog, asked, timer.Token),
                SshPasswordCredential => new PasswordLogin(dialog, asked, timer.Token),
                _ => throw new ArgumentException(
                    $"{credential.GetType().Name} is not a known credential.",
                    nameof(credential)
                ),
            };

        PublicKeyLogin ByKey(IKeySource source) => new(source, dialog, shared);
    }

    private SshProtection Describe(
        ExchangeResult exchange,
        SshHostCertificate? certificate,
        IEnumerable<string> weakLogin
    ) =>
        new(
            exchange.Algorithms.KeyExchange,
            exchange.Algorithms.CipherToClient,
            new SshHostKey(
                target.Host,
                target.Port,
                exchange.HostKey.Type,
                exchange.HostKey.Fingerprint
            )
            {
                KeyName = target.KeyName,
            }
        )
        {
            Certificate = certificate,
            Weak =
            [
                .. exchange.Weak,
                .. weakLogin.Select(name => new SshWeakness(SshAlgorithmKind.LoginSignature, name)),
            ],
        };

    private SshException Explain(Exception failure, LoginTimer timer)
    {
        // A reason of its own is better than the time that ran out meanwhile.
        if (failure is SshException { Failure: not SshFailure.ConnectionLost } known)
        {
            return known;
        }
        if (timer.Expired)
        {
            return new SshException(
                SshFailure.TimedOut,
                $"The login took longer than {target.Timeout.TotalSeconds} s.",
                failure
            )
            {
                Limit = target.Timeout,
            };
        }
        return failure as SshException
            ?? new SshException(
                failure is IOException or ObjectDisposedException
                    ? SshFailure.ConnectionLost
                    : SshFailure.Other,
                failure.Message,
                failure
            );
    }
}
