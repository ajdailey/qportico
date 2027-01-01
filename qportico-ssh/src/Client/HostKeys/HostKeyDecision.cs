using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>
/// Decides whether to go on with a host, from the known-hosts files and the user's answer. One
/// attempt to connect has one.
/// </summary>
internal sealed class HostKeyDecision
{
    private readonly SshTarget _target;
    private readonly ISshQuestions _questions;
    private readonly IClientLog _log;
    private readonly TimeProvider _time;
    private readonly KnownHostsName _name;
    private readonly HostKeyFiles _files;

    /// <summary>Prepares the decision; reads nothing yet.</summary>
    /// <param name="target">The host, and the files: a new key goes to the first.</param>
    /// <param name="questions">Asks the user. The caller stops the login's clock meanwhile.</param>
    /// <param name="log">Learns what was trusted, and what could not be written.</param>
    /// <param name="os">Opens the files.</param>
    /// <param name="time">Gives the time, for the validity of a certificate.</param>
    internal HostKeyDecision(
        SshTarget target,
        ISshQuestions questions,
        IClientLog log,
        OsTraits os,
        TimeProvider time
    )
    {
        _time = time;
        _target = target;
        _questions = questions;
        _log = log;
        _name = new KnownHostsName(target.Host, target.Port, target.KeyName);
        _files = new HostKeyFiles(target, _name, os);
    }

    /// <summary>How long the first verdict can still take once the connection has ended.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>Ends the login, unlike the token of a decision, which also ends with the connection.</summary>
    internal CancellationToken Login { get; init; }

    /// <summary>Whether the last offer had certificates in front of every plain key.</summary>
    private bool _certificatesFirst;

    /// <summary>
    /// Whether <see cref="DecideAsync"/> refused a changed key although an authority is known, and the offer had
    /// led the host to the plain key: another connection can bring a certificate.
    /// </summary>
    internal bool CanAskForCertificate { get; private set; }

    /// <summary>The certificate that <see cref="DecideByCertificateAsync"/> accepted for a changed key.</summary>
    internal SshHostCertificate? Replacement { get; private set; }

    /// <summary>The certificate that made the host trusted; null when none did.</summary>
    internal SshHostCertificate? Certificate { get; private set; }

    /// <summary>
    /// Makes our offer, with the types of the known keys first: a host that still has a known key then
    /// shows it. Certificates are part of it only when an authority is known for the host and port.
    /// It is no decision; <see cref="DecideAsync"/> reads the files again.
    /// </summary>
    /// <param name="cancel">Ends the reading.</param>
    /// <param name="certificatesFirst">Whether certificates go in front of known keys in any case.</param>
    /// <exception cref="SshException">A file exists and cannot be read.</exception>
    /// <exception cref="ArgumentException">See <see cref="Offers.Create"/>.</exception>
    internal async Task<Offers> OfferAsync(CancellationToken cancel, bool certificatesFirst = false)
    {
        var least = Offers.Create(_target.Required, _target.AllowWeak).LeastRsaBits;
        var files = await _files.ReadAsync(cancel).ConfigureAwait(false);
        var revoked = files
            .SelectMany(file => file.Lines)
            .Where(line => line is { Kind: LineKind.Revoked, Key: not null })
            .Select(line => line.Key!.Fingerprint)
            .ToHashSet();
        // A key that is revoked or too short for us must not lead the host to it, away from a better one it may
        // have.
        var types = files
            .SelectMany(file => file.Lines)
            .Where(line =>
                line is { Kind: LineKind.Key, Key: not null }
                && !revoked.Contains(line.Key.Fingerprint)
            )
            .GroupBy(line => line.Key!.Type)
            .Where(keys =>
                keys.Take(HostKeyVerdict.MostKnown).Any(line => line.Key!.IsUsable(least))
            )
            .Select(keys => keys.Key);
        string[] known = [.. types];
        var offers = Offers.Create(_target.Required, _target.AllowWeak, known);
        var authorities = files
            .SelectMany(file => file.Lines)
            .Where(line => line is { Kind: LineKind.Authority, Key: not null })
            .ToList();
        if (authorities.Count == 0)
        {
            return offers;
        }
        // An authority for every host need not be this one's: its certificate by another one would hide the known
        // key. An authority for this host goes first, so that nobody can lead around it.
        var plainFirst = !certificatesFirst && authorities.All(line => line.EveryHost) ? known : [];
        _certificatesFirst = plainFirst.Length == 0;
        return offers.WithCertificates(plainFirst);
    }

    /// <summary>
    /// Returns when the key is trusted; <see cref="KeyExchange.RunAsync"/> calls it once the host has
    /// proved that it holds the key.
    /// </summary>
    /// <remarks>
    /// The files are read again after an answer, and once more while the key is written: an answer
    /// counts only while they still raise the same question.
    /// The first verdict needs no answer, so it outlives the connection: a host that hangs up behind its key must
    /// not hide that the key is changed or revoked.
    /// </remarks>
    /// <param name="host">The key, and the certificate that came with it.</param>
    /// <param name="cancel">Ends the question, and after <see cref="Patience"/> the first verdict.</param>
    /// <exception cref="SshException">The key is not trusted.</exception>
    /// <exception cref="Wire.ProtocolException">The certificate is not for hosts, or its signature is wrong.</exception>
    internal async Task DecideAsync(HostIdentity host, CancellationToken cancel)
    {
        var key = host.Key;
        HostKeyVerdict? answered = null;
        var answer = SshTrust.No;
        var check = CreateCheck(host);
        var verdict = await JudgeFirstAsync(key, check, cancel).ConfigureAwait(false);
        while (true)
        {
            CanAskForCertificate =
                verdict is { State: HostKeyState.Changed, HasAuthority: true }
                && check is null
                && !_certificatesFirst;
            ThrowIfRefused(verdict);
            if (!verdict.IsQuestion)
            {
                Certificate =
                    verdict.State == HostKeyState.Certified ? Describe(host.Certificate!) : null;
                return;
            }
            if (!verdict.AsksAs(answered))
            {
                cancel.ThrowIfCancellationRequested();
                answer = await AskAsync(verdict, cancel).ConfigureAwait(false);
                answered = verdict;
                verdict = await JudgeAsync(key, check, cancel).ConfigureAwait(false);
                continue;
            }
            if (answer == SshTrust.Once)
            {
                _log.Information($"Trusted {key.Fingerprint} for this connection only");
                return;
            }
            verdict = await RememberAsync(key, check, verdict, cancel).ConfigureAwait(false);
            if (verdict.AsksAs(answered))
            {
                return;
            }
        }
    }

    private async Task<HostKeyVerdict> JudgeFirstAsync(
        PublicKey key,
        CertificateCheck? check,
        CancellationToken cancel
    )
    {
        using var late = new CancellationTokenSource(Timeout.InfiniteTimeSpan, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(late.Token, Login);
        using var ending = cancel.Register(() => late.CancelAfter(Patience));
        var contents = await _files.ReadAsync(either.Token).ConfigureAwait(false);
        contents.ForEach(LogProblems);
        WarnIgnored(contents);
        var verdict = HostKeyVerdict.Judge(key, check, _target, contents, either.Token);
        LogCertificate(check, verdict);
        return verdict;
    }

    /// <summary>
    /// Returns when a valid certificate vouches for the key. Nothing else counts here, not even a known key, and
    /// nobody is asked. The parameters are those of <see cref="DecideAsync"/>.
    /// </summary>
    /// <exception cref="SshException">No certificate vouches for it.</exception>
    /// <exception cref="Wire.ProtocolException">The certificate is not for hosts, or its signature is wrong.</exception>
    internal async Task DecideByCertificateAsync(HostIdentity host, CancellationToken cancel)
    {
        var check = CreateCheck(host);
        var verdict = await JudgeAsync(host.Key, check, cancel).ConfigureAwait(false);
        LogCertificate(check, verdict);
        if (verdict.State != HostKeyState.Certified)
        {
            throw Refusal(SshFailure.HostNotTrusted, "has no valid certificate", verdict);
        }
        Certificate = Replacement = Describe(host.Certificate!);
    }

    private CertificateCheck? CreateCheck(HostIdentity host) =>
        host.Certificate is { } shown
            ? new CertificateCheck(shown, _name, _time.GetUtcNow())
            : null;

    /// <summary>Tells the user about the first line without effect that can be a revocation.</summary>
    private void WarnIgnored(IReadOnlyList<KnownHostsContent> files)
    {
        if (
            files.FirstOrDefault(file => file.Ignored is not null) is
            { Ignored: var (line, hasUnknownMarker) } file
        )
        {
            _questions.WarnRevocationIgnored(file.Path, line, hasUnknownMarker);
        }
    }

    private async Task<HostKeyVerdict> JudgeAsync(
        PublicKey key,
        CertificateCheck? check,
        CancellationToken cancel
    ) =>
        HostKeyVerdict.Judge(
            key,
            check,
            _target,
            await _files.ReadAsync(cancel).ConfigureAwait(false),
            cancel
        );

    private static SshHostCertificate Describe(Certificate certificate) =>
        new(
            certificate.Identifier,
            certificate.AuthorityType,
            certificate.AuthorityFingerprint,
            certificate.ValidUntil
        );

    /// <summary>Says what the certificate was good for. Its text is the host's, cleaned.</summary>
    private void LogCertificate(CertificateCheck? check, HostKeyVerdict verdict)
    {
        if (check is null)
        {
            return;
        }
        if (verdict.RevokedAuthority is { } revoked)
        {
            _log.Warning(
                $"The authority {revoked.Type} {revoked.Fingerprint} is revoked. It signed the "
                    + $"certificate of {_name}, {check.Certificate}"
            );
        }
        else if (verdict.Problem is { } problem)
        {
            _log.Warning(
                $"The certificate of {_name} does not count: {check.Explain(problem)}; {check.Certificate}"
            );
        }
        else if (verdict.State == HostKeyState.Certified)
        {
            _log.Information(
                $"A certificate vouches for {_name}, signed by {check.Certificate.AuthorityType} "
                    + $"{check.Certificate.AuthorityFingerprint}; {check.Certificate}"
            );
        }
    }

    /// <summary>Names the lines that do not count, or not as whole ones. Called once an attempt.</summary>
    private void LogProblems(KnownHostsContent file)
    {
        var path = ShownText.Of(file.Path);
        var damaged = file.Lines.Where(line => line.Key is null).ToList();
        foreach (var line in damaged.Take(KnownHostsFile.MostProblems))
        {
            var why = line.IsMisspelled
                ? "a misspelled @revoked marker"
                : "a key that cannot be read";
            _log.Warning($"{path}: Line {line.Number} has {why}");
        }
        foreach (var problem in file.Problems)
        {
            _log.Warning($"{path}: {problem}");
        }
        var more = Math.Max(0, damaged.Count - KnownHostsFile.MostProblems) + file.MoreProblems;
        if (more > 0)
        {
            _log.Warning($"{path}: {more} more lines cannot be read");
        }
    }

    /// <summary>Asks the question that fits. A cancel ends the wait also when the question ignores it.</summary>
    /// <exception cref="SshException">The answer is no, or none we know.</exception>
    private async Task<SshTrust> AskAsync(HostKeyVerdict verdict, CancellationToken cancel)
    {
        var asking =
            verdict.State == HostKeyState.New
                ? _questions.TrustHostAsync(
                    verdict.Warning.Shown,
                    verdict.Warning.Certificate is not null,
                    cancel
                )
                : _questions.TrustOtherKeyAsync(verdict.Warning, cancel);
        var answer = await asking.AsTask().WaitAsync(cancel).ConfigureAwait(false);
        return answer is SshTrust.Once or SshTrust.Always
            ? answer
            : throw Refusal(SshFailure.HostNotTrusted, "was not trusted", verdict);
    }

    /// <summary>
    /// Writes the key to the first file. A failure is a warning: the user has trusted the key, and is
    /// asked again next time.
    /// </summary>
    /// <returns>What the files say at the moment of the write. It decides whether there is one.</returns>
    private async Task<HostKeyVerdict> RememberAsync(
        PublicKey key,
        CertificateCheck? check,
        HostKeyVerdict asked,
        CancellationToken cancel
    )
    {
        if (_files.First is not { } file || !_name.CanBeWritten)
        {
            _log.Warning($"The key of {_name} was not remembered: no file, or no name for one");
            _questions.WarnHostNotRemembered(_files.First is null ? null : _target.KnownHosts[0]);
            return asked;
        }
        var path = _target.KnownHosts[0];
        var others = await _files.ReadOthersAsync(cancel).ConfigureAwait(false);
        var now = asked;
        try
        {
            await file.AppendAsync(
                    first =>
                    {
                        now = HostKeyVerdict.Judge(key, check, _target, [first, .. others], cancel);
                        return now.AsksAs(asked)
                            ? $"{_name.Write(first.HasHashed || _target.HashNames)} {key.Line}"
                            : null;
                    },
                    cancel
                )
                .ConfigureAwait(false);
            if (now.AsksAs(asked))
            {
                _log.Information($"Added the key of {_name} to {ShownText.Of(path)}");
            }
        }
        catch (Exception e)
            when (e is UnauthorizedAccessException or (IOException and not SshException))
        {
            _log.Warning(
                $"The key of {_name} was not added to {ShownText.Of(path)}: {ShownText.Of(e.Message)}"
            );
            _questions.WarnHostNotRemembered(path);
        }
        return now;
    }

    private void ThrowIfRefused(HostKeyVerdict verdict)
    {
        switch (verdict.State)
        {
            case HostKeyState.Revoked when verdict.RevokedAuthority is { } authority:
                throw new SshException(
                    SshFailure.HostKeyRevoked,
                    $"The authority {authority.Fingerprint} of the host's certificate is revoked."
                )
                {
                    HostKey = verdict.Warning.Shown,
                    RevokedAuthority = authority,
                };
            case HostKeyState.Revoked:
                throw Refusal(SshFailure.HostKeyRevoked, "is revoked", verdict);
            case HostKeyState.PerhapsRevoked:
                throw _files.Unreadable(
                    verdict.Path!,
                    $"has a damaged @revoked line, {verdict.Line}, which can mean this host's key."
                );
            case HostKeyState.Changed:
                throw Refusal(SshFailure.HostKeyChanged, "is not the known one", verdict);
            case HostKeyState.New or HostKeyState.Unexpected when _target.KnownHostsOnly:
                throw Refusal(SshFailure.HostKeyUnknown, "is not known, and must be", verdict);
        }
    }

    private static SshException Refusal(SshFailure failure, string why, HostKeyVerdict verdict) =>
        new(failure, $"The host's key {verdict.Warning.Shown.Fingerprint} {why}.")
        {
            HostKey = verdict.Warning.Shown,
            HasAuthority = verdict.HasAuthority,
        };
}
