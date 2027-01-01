using System.Globalization;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>The question and the failures of a proxy. Its text is cleaned here.</summary>
internal static class ProxyTexts
{
    /// <summary>
    /// Asks for the password. It names the proxy in the title and beside the field, so that nobody types the
    /// password of the host.
    /// </summary>
    internal static QuestionForm Form(ProxyPasswordQuestion question)
    {
        var name = Name(question.Proxy);
        var text = Messages.Format(
            UiText.AskProxyPasswordText,
            name,
            Clean(question.Proxy.User ?? "")
        );
        return new(
            Messages.Format(UiText.AskProxyPasswordTitle, name),
            UiText.ButtonLogIn,
            UiText.ButtonCancel
        )
        {
            Text = string.Join('\n', [.. Before(question).Select(Messages.Get), text]),
            Hint = Messages.Get(Hint(question)),
            Fields = [new(Messages.Get(UiText.AskProxyPasswordField), Secret: true)],
        };
    }

    private static IEnumerable<UiText> Before(ProxyPasswordQuestion question)
    {
        if (question.Attempt > 1)
        {
            yield return UiText.AskProxyPasswordAgain;
        }
        switch (question)
        {
            case { Login: SshProxyLogin.PasswordAfterDigest, Proxy.Kind: SshProxyKind.Https }:
                yield return UiText.AskProxyPasswordTlsNoDigest;
                break;
            case { Login: SshProxyLogin.PasswordAfterDigest }:
                yield return UiText.AskProxyPasswordNoDigest;
                break;
            case { Login: SshProxyLogin.PasswordBesideDigest, Proxy.Kind: SshProxyKind.Https }:
                yield return UiText.AskProxyPasswordTlsBesideDigest;
                break;
            case { Login: SshProxyLogin.PasswordBesideDigest }:
                yield return UiText.AskProxyPasswordBesideDigest;
                break;
            case { Login: SshProxyLogin.OtherDigest, Proxy.Kind: SshProxyKind.Https }:
                yield return UiText.AskProxyPasswordTlsOtherDigest;
                break;
            case { Login: SshProxyLogin.OtherDigest }:
                yield return UiText.AskProxyPasswordOtherDigest;
                break;
        }
    }

    private static UiText Hint(ProxyPasswordQuestion question) =>
        question switch
        {
            {
                Proxy.Kind: SshProxyKind.Https,
                Login: SshProxyLogin.Digest or SshProxyLogin.OtherDigest
            } => UiText.AskProxyPasswordTlsDigestHint,
            { Proxy.Kind: SshProxyKind.Https } => UiText.AskProxyPasswordTlsHint,
            { Login: SshProxyLogin.Digest or SshProxyLogin.OtherDigest } =>
                UiText.AskProxyPasswordDigestHint,
            _ => UiText.AskProxyPasswordHint,
        };

    /// <summary>Says why there is no connection through a proxy; null for any other failure.</summary>
    /// <param name="reason">The failure.</param>
    /// <param name="destination">Where the session goes.</param>
    internal static string? Failure(SshException reason, string destination)
    {
        var name = reason.Proxy is { } proxy ? Name(proxy) : "?";
        return reason.Failure switch
        {
            SshFailure.TimedOut when reason is { Proxy: not null, Limit: { } limit } =>
                Messages.Format(UiText.FailureProxyTimedOut, name, limit.TotalSeconds),
            SshFailure.ProxyUnreachable => Messages.Format(UiText.FailureProxyUnreachable, name),
            SshFailure.ProxyRefused => Messages.Format(
                UiText.FailureProxyRefused,
                name,
                destination,
                Answer(reason)
            ),
            SshFailure.ProxyNotUnderstood => Messages.Format(
                UiText.FailureProxyNotUnderstood,
                name
            ),
            SshFailure.ProxyNotProven => Messages.Format(UiText.FailureProxyNotProven, name),
            SshFailure.ProxyPasswordUnusable => Messages.Format(
                UiText.FailureProxyPassword,
                name,
                reason.LongestPassword ?? 0
            ),
            SshFailure.ProxyCertificateRefused => string.Join(
                '\n',
                CertificateTexts(reason.ProxyCertificate ?? [])
                    .Select(Messages.Get)
                    .Prepend(Messages.Format(UiText.FailureProxyCertificate, name))
            ),
            SshFailure.ProxyLoginRefused => Messages.Format(
                reason.Proxy is { User: null }
                    ? UiText.FailureProxyNoUser
                    : UiText.FailureProxyLoginRefused,
                name
            ),
            SshFailure.ProxyLoginUnsupported => reason.ProxyAnswer?.Text is { Length: > 0 } logins
                ? Messages.Format(UiText.FailureProxyOtherLogins, name, Clean(logins))
                : Messages.Format(UiText.FailureProxyOtherLogin, name),
            _ => null,
        };
    }

    private static IEnumerable<UiText> CertificateTexts(
        IReadOnlyList<SshProxyCertificateProblem> problems
    ) =>
        problems.Select(problem =>
            problem switch
            {
                SshProxyCertificateProblem.UnknownAuthority => UiText.ProxyCertificateAuthority,
                SshProxyCertificateProblem.OtherName => UiText.ProxyCertificateName,
                SshProxyCertificateProblem.NoName => UiText.ProxyCertificateNoName,
                SshProxyCertificateProblem.OutsideValidity => UiText.ProxyCertificateTime,
                // With another name the system says only that there is more, and so does the log.
                _ when problems.Contains(SshProxyCertificateProblem.OtherName) =>
                    UiText.ProxyCertificateMore,
                _ => UiText.ProxyCertificateOther,
            }
        );

    private static string Answer(SshException reason)
    {
        if (reason.ProxyAnswer is not { } answer)
        {
            return Messages.Get(UiText.ProxyNoAnswer);
        }
        if (reason.Proxy?.Kind == SshProxyKind.Socks5 && Socks(answer.Code) is { } known)
        {
            return Messages.Get(known);
        }
        var text = Clean($"{answer.Code.ToString(CultureInfo.InvariantCulture)} {answer.Text}");
        return Messages.Format(UiText.ProxyAnswer, text);
    }

    /// <summary>The replies of SOCKS 5 the user can do something about (RFC 1928 Sec 6).</summary>
    private static UiText? Socks(int code) =>
        code switch
        {
            2 => UiText.ProxyNotAllowed,
            3 or 4 => UiText.ProxyHostUnreachable,
            5 => UiText.ProxyHostRefused,
            _ => null,
        };

    private static string Name(SshProxy proxy) => Clean(proxy.ToString());

    private static string Clean(string text) => HostText.Clean(text, new(HostTextLength.Question));
}
