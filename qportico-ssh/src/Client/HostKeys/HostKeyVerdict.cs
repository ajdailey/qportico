using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>What the known-hosts files say about the key a host shows.</summary>
internal enum HostKeyState
{
    /// <summary>A line about this host has the key.</summary>
    Known,

    /// <summary>A certificate of an authority for this host has the key.</summary>
    Certified,

    /// <summary>The key must never be accepted.</summary>
    Revoked,

    /// <summary>A line that revokes a key is damaged, and can mean this one.</summary>
    PerhapsRevoked,

    /// <summary>The host is known by another key of the same type.</summary>
    Changed,

    /// <summary>Another key, or a certificate, was expected.</summary>
    Unexpected,

    /// <summary>Nothing is known about the host.</summary>
    New,
}

/// <summary>The judgment of one key. <see cref="Judge"/> has the rows in their order.</summary>
/// <param name="State">What the files say.</param>
/// <param name="Warning">The key shown and what was expected.</param>
/// <param name="Problem">
/// Why the certificate does not count; null for a valid one and for a plain key. The key is judged as if it had
/// come alone then.
/// </param>
/// <param name="Path">The file with the damaged line that revokes a key.</param>
/// <param name="Line">The number of that line.</param>
/// <param name="RevokedAuthority">The certificate's authority, when that is what is revoked.</param>
/// <param name="HasAuthority">For a changed key, whether an authority is known that did not vouch for it.</param>
internal sealed record HostKeyVerdict(
    HostKeyState State,
    SshHostKeyWarning Warning,
    SshCertificateProblem? Problem = null,
    string? Path = null,
    int Line = 0,
    SshHostKey? RevokedAuthority = null,
    bool HasAuthority = false
)
{
    /// <summary>The most known keys the user is shown.</summary>
    internal const int MostKnown = 32;

    /// <summary>Whether the user decides.</summary>
    internal bool IsQuestion => State is HostKeyState.Unexpected or HostKeyState.New;

    /// <summary>Whether an answer to the other one answers this one too.</summary>
    internal bool AsksAs(HostKeyVerdict? other) =>
        IsQuestion
        && State == other?.State
        && Warning.Certificate == other.Warning.Certificate
        && Warning.HasUnreadable == other.Warning.HasUnreadable
        && Warning.Known.SequenceEqual(other.Warning.Known);

    /// <summary>Judges a key whose signature was verified. The first row that fits counts.</summary>
    /// <param name="key">The key; with a certificate the one in it.</param>
    /// <param name="certificate">The certificate that came with it, or null.</param>
    /// <param name="target">The host.</param>
    /// <param name="files">What every file says about the host.</param>
    /// <param name="cancel">Ends the comparison.</param>
    internal static HostKeyVerdict Judge(
        PublicKey key,
        CertificateCheck? certificate,
        SshTarget target,
        IReadOnlyList<KnownHostsContent> files,
        CancellationToken cancel
    )
    {
        // A line whose key cannot be read counts at the end, or when it revokes one.
        var lines = files
            .SelectMany(file => file.Lines)
            .Where(line => line.Key is not null)
            .ToList();
        var shown = Describe(key.Type, key.Fingerprint);
        var problem = certificate?.FindProblem(lines);
        if (Any(LineKind.Revoked, line => line.Key!.Is(key)))
        {
            return Is(HostKeyState.Revoked);
        }
        if (
            certificate?.Certificate is { } signed
            && Any(LineKind.Revoked, line => line.Key!.Is(signed.Authority))
        )
        {
            return Is(HostKeyState.Revoked) with
            {
                RevokedAuthority = Describe(signed.AuthorityType, signed.AuthorityFingerprint),
            };
        }
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            if (file.Lines.FirstOrDefault(IsDamagedRevocation) is { } damaged)
            {
                return Is(HostKeyState.PerhapsRevoked) with
                {
                    Path = file.Path,
                    Line = damaged.Number,
                };
            }
        }
        if (certificate is not null && problem is null)
        {
            return Is(HostKeyState.Certified);
        }
        if (Any(LineKind.Key, line => line.Key!.Is(key)))
        {
            return Is(HostKeyState.Known);
        }
        if (Any(LineKind.Key, line => line.Key!.Type == key.Type))
        {
            return Is(HostKeyState.Changed) with
            {
                HasAuthority = Any(LineKind.Authority, _ => true),
            };
        }
        var known = lines
            .Where(line => line.Kind == LineKind.Key)
            .Select(line => Describe(line.Key!.Type, line.Key.Fingerprint))
            .Distinct()
            .Take(MostKnown)
            .ToList();
        var expected = Expected();
        // The host is no new one when a line names it, whatever its key was.
        var hasUnreadable = files
            .SelectMany(file => file.Lines)
            .Any(line => line is { Key: null, EveryHost: false });
        return known.Count > 0 || expected is not null || hasUnreadable
            ? new(
                HostKeyState.Unexpected,
                new(shown, known, expected) { HasUnreadable = hasUnreadable },
                problem
            )
            : new(
                HostKeyState.New,
                new(
                    shown,
                    [],
                    Any(LineKind.Authority, _ => true)
                        ? problem ?? SshCertificateProblem.Missing
                        : null
                ),
                problem
            );

        // Why a certificate was due and does not count; null when none was.
        SshCertificateProblem? Expected()
        {
            // An authority for every host would turn each new host into a warning, unless it has signed.
            var isKnown =
                Any(LineKind.Authority, line => !line.EveryHost)
                || problem is not (null or SshCertificateProblem.UnknownAuthority);
            return isKnown ? problem ?? SshCertificateProblem.Missing
                : Any(LineKind.AuthorityElsewhere, _ => true) ? SshCertificateProblem.OtherPort
                : null;
        }

        bool Any(LineKind kind, Func<KnownHostsLine, bool> fits) =>
            lines.Any(line =>
            {
                cancel.ThrowIfCancellationRequested();
                return line.Kind == kind && fits(line);
            });

        HostKeyVerdict Is(HostKeyState state) => new(state, new(shown, [], null), problem);

        SshHostKey Describe(string type, string fingerprint) =>
            new(target.Host, target.Port, type, fingerprint) { KeyName = target.KeyName };
    }

    private static bool IsDamagedRevocation(KnownHostsLine line) =>
        line is { Kind: LineKind.Revoked, Key: null };
}
