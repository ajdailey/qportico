using System.Globalization;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>What the two sides agreed on. Not authentic until the host's signature is verified.</summary>
/// <param name="KeyExchange">The key exchange.</param>
/// <param name="HostKey">The algorithm of the host's signature.</param>
/// <param name="CipherToHost">The cipher for what we send.</param>
/// <param name="CipherToClient">The cipher for what the host sends.</param>
/// <param name="MacToHost">The MAC for what we send; null when the cipher has its own tag.</param>
/// <param name="MacToClient">The same for what the host sends.</param>
/// <param name="Strict">Whether both sides know the strict key exchange.</param>
/// <param name="SkipGuess">Whether the host's next packet is a wrong guess, to drop unread.</param>
internal sealed record Algorithms(
    string KeyExchange,
    string HostKey,
    string CipherToHost,
    string CipherToClient,
    string? MacToHost,
    string? MacToClient,
    bool Strict,
    bool SkipGuess
);

/// <summary>Finds the algorithms both sides have (RFC 4253 Sec 7.1).</summary>
internal static class Negotiation
{
    /// <summary>The most of the host's names a failure lists.</summary>
    internal const int MostNames = 32;

    /// <summary>Compares our lists with the host's <c>KEXINIT</c>.</summary>
    /// <exception cref="SshException">
    /// The two have nothing in common for some use, or nothing the user accepts.
    /// </exception>
    internal static Algorithms Match(Offers ours, KeyExchangeInit host)
    {
        var keyExchange = ours.KeyExchanges.FirstOrDefault(host.KeyExchanges.Contains)
            ?? throw Missing(
                SshAlgorithmKind.KeyExchange,
                [.. host.KeyExchanges.Except(Offers.HostMarkers)]
            );
        var hostKey = Find(SshAlgorithmKind.HostKey, ours.HostKeys, host.HostKeys);
        var toHost = Find(SshAlgorithmKind.Cipher, ours.Ciphers, host.CiphersToHost);
        var toClient = Find(SshAlgorithmKind.Cipher, ours.CiphersToClient, host.CiphersToClient);
        var strict = ours.Strict ?? host.KeyExchanges.Any(IsStrictMarker);
        var macToHost = FindMac(toHost, ours.Macs, host.MacsToHost);
        var macToClient = FindMac(toClient, ours.MacsToClient, host.MacsToClient);
        RequireNoCompression(host.CompressionToHost);
        RequireNoCompression(host.CompressionToClient);
        RequireStrict(toHost, macToHost, host.CiphersToHost);
        RequireStrict(toClient, macToClient, host.CiphersToClient);
        var wrongGuess =
            host.KeyExchanges[0] != ours.KeyExchanges[0] || host.HostKeys[0] != ours.HostKeys[0];
        return new Algorithms(
            keyExchange,
            hostKey,
            toHost,
            toClient,
            macToHost,
            macToClient,
            strict,
            host.FirstPacketFollows && wrongGuess
        );

        string Find(
            SshAlgorithmKind kind,
            IReadOnlyList<string> own,
            IReadOnlyList<string> theirs
        ) => own.FirstOrDefault(theirs.Contains) ?? throw Missing(kind, theirs);

        // A MAC that needs the strict exchange, which the host does not have, only when there is no
        // other: RequireStrict then refuses it and gives the reason.
        string? FindMac(string cipher, IReadOnlyList<string> own, IReadOnlyList<string> theirs) =>
            PacketCiphers.HasOwnTag(cipher)
                ? null
                : own.FirstOrDefault(name =>
                    theirs.Contains(name) && (strict || !PacketCiphers.NeedsStrict(cipher, name))
                ) ?? Find(SshAlgorithmKind.Mac, own, theirs);

        void RequireStrict(string cipher, string? mac, IReadOnlyList<string> theirs)
        {
            if (!strict && PacketCiphers.NeedsStrict(cipher, mac))
            {
                throw Fail(
                    SshAlgorithmKind.Cipher,
                    theirs,
                    $"The host has {cipher} {mac} without the strict key exchange it needs."
                );
            }
        }

        SshException Missing(SshAlgorithmKind kind, IReadOnlyList<string> theirs) =>
            Fail(
                kind,
                theirs,
                $"No {kind} in common. The host has: {string.Join(", ", theirs.Take(MostNames))}"
            );

        SshException Fail(SshAlgorithmKind kind, IReadOnlyList<string> theirs, string text) =>
            new(
                kind == SshAlgorithmKind.KeyExchange
                && ours.Required > KeyExchangeProtection.Classical
                    ? SshFailure.ProtectionTooWeak
                    : SshFailure.NoCommonAlgorithm,
                text
            )
            {
                // WireReader takes only printable ASCII as a name, so they are clean.
                Mismatch = new SshMismatch(
                    kind,
                    [.. theirs.Take(MostNames)],
                    WeakWouldHelp(ours, host)
                ),
            };
    }

    /// <summary>
    /// The failure for a host whose RSA key is too short. With the setting only a key that it does not
    /// allow gets here.
    /// </summary>
    internal static SshException ShortKey(Offers ours, int bits) =>
        new(SshFailure.NoCommonAlgorithm, $"The host's RSA key has only {bits} bits.")
        {
            Mismatch = new SshMismatch(
                SshAlgorithmKind.HostKeySize,
                [bits.ToString(CultureInfo.InvariantCulture)],
                ours.Required == KeyExchangeProtection.Classical
                    && bits >= PublicKey.LeastWeakRsaBits
            ),
        };

    /// <summary>
    /// Whether every list would have a match with the weak names. Not for a later exchange, which
    /// offers no more than the first one chose.
    /// </summary>
    private static bool WeakWouldHelp(Offers ours, KeyExchangeInit host)
    {
        if (
            ours.AllowWeak
            || ours.Required > KeyExchangeProtection.Classical
            || ours.Strict is not null
        )
        {
            return false;
        }
        try
        {
            Match(ours.AddWeak(), host);
            return true;
        }
        catch (SshException)
        {
            // The answer; the caller reports the failure it already has.
            return false;
        }
    }

    /// <summary>Each name counts with its counterpart only; we always send both.</summary>
    private static bool IsStrictMarker(string name) =>
        name is "kex-strict-s" or "kex-strict-s-v00@openssh.com";

    /// <summary>No setting of the user has a part in it, so the failure names no mismatch.</summary>
    private static void RequireNoCompression(IReadOnlyList<string> theirs)
    {
        if (!Offers.Compression.Any(theirs.Contains))
        {
            throw new SshException(
                SshFailure.NoCommonAlgorithm,
                "The host does not go without compression. It has: "
                    + string.Join(", ", theirs.Take(MostNames))
            );
        }
    }
}
