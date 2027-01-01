using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.Core.Security;
using QPortico.Core.Ssh;

namespace QPortico.App.Controller;

/// <summary>
/// The lines that say that a connection has a classical key exchange, weak algorithms or both.
/// </summary>
internal static class ProtectionTexts
{
    /// <summary>Returns the line for the connection to the destination, or null when it has neither.</summary>
    internal static string? Weak(SshProtection protection)
    {
        var exchange = SessionTexts.Short(protection.KeyExchange);
        return (protection.Level, protection.Weak.Count) switch
        {
            (KeyExchangeProtection.Classical, 0) => Messages.Format(
                UiText.SessionClassical,
                exchange
            ),
            (KeyExchangeProtection.Classical, _) => Messages.Format(
                UiText.SessionClassicalWeak,
                exchange,
                Names(protection)
            ),
            (_, 0) => null,
            _ => Messages.Format(UiText.SessionWeak, Names(protection)),
        };
    }

    /// <summary>Returns the line for the connection to a jump host.</summary>
    internal static string Weak(WeakJumpHost weak)
    {
        var (host, protection) = weak;
        var name = Destination.Of(host);
        var exchange = SessionTexts.Short(protection.KeyExchange);
        return (protection.Level, protection.Weak.Count) switch
        {
            (KeyExchangeProtection.Classical, 0) => Messages.Format(
                UiText.SessionJumpClassical,
                name,
                exchange
            ),
            (KeyExchangeProtection.Classical, _) => Messages.Format(
                UiText.SessionJumpClassicalWeak,
                name,
                exchange,
                Names(protection)
            ),
            _ => Messages.Format(UiText.SessionJumpWeak, name, Names(protection)),
        };
    }

    /// <summary>Our own names of algorithms, so there are few.</summary>
    private static string Names(SshProtection protection) =>
        string.Join(
            ", ",
            protection
                .Weak.Select(each =>
                    each.Kind == SshAlgorithmKind.HostKeySize
                        ? Messages.Format(UiText.WeakHostKeySize, SessionTexts.Short(each.Name))
                        : SessionTexts.Short(each.Name)
                )
                .Distinct()
        );
}
