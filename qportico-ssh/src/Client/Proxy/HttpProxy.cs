using System.Buffers.Text;
using System.Globalization;
using System.Text;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>Asks an HTTP proxy for a connection: <c>CONNECT</c>, RFC 9110 Sec 9.3.6.</summary>
internal static class HttpProxy
{
    /// <summary>The most header lines.</summary>
    internal const int MostLines = 100;

    /// <summary>The most bytes of a password.</summary>
    internal const int LongestPassword = 1_024;

    /// <summary>The most characters of the proxy's text that are kept.</summary>
    internal const int LongestText = 200;

    private const string _basic = "Basic";
    private const string _method = "CONNECT";
    private const string _authorization = "Proxy-Authorization: ";
    private const int _wantsLogin = 407;
    private const int _switching = 101;

    /// <summary>Sends the request and reads the answer up to its last header line.</summary>
    /// <param name="stream">The connection to the proxy.</param>
    /// <param name="host">The host.</param>
    /// <param name="user">The user name on the proxy.</param>
    /// <param name="password">The password; null sends none.</param>
    /// <param name="digest">Sends a digest of the password; null sends the password itself.</param>
    /// <exception cref="ProtocolException">The answer is not one of HTTP.</exception>
    /// <exception cref="ProxyProofException">The proxy did not prove that it knows the password.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal static async Task<ProxyReply> ConnectAsync(
        ProxyStream stream,
        ProxyDestination host,
        string? user,
        SecretText? password,
        DigestLogin? digest = null
    )
    {
        if (password is not null && Encoding.UTF8.GetByteCount(password.Span) > LongestPassword)
        {
            throw new ArgumentException("The password is too long.", nameof(password));
        }
        using var answer = password is null
            ? null
            : digest?.Answer(user ?? "", password, _method, host.Authority);
        using (
            var request = answer is null
                ? Write(host, user, password, out var length)
                : Write(host, answer, out length)
        )
        {
            await stream.SendAsync(request.Array.AsMemory(0, length)).ConfigureAwait(false);
        }
        for (var lines = 0; ; )
        {
            var (code, text) = ReadStatus(await stream.ReadLineAsync().ConfigureAwait(false));
            var isInterim = code is >= 100 and < 200 and not _switching;
            if (!isInterim && code is not (>= 200 and < 300 or _wantsLogin))
            {
                return new(ProxyResult.Refused, code, text);
            }
            var offered = new List<HttpChallenge>();
            var headers = await ReadHeadersAsync(stream, MostLines - lines).ConfigureAwait(false);
            lines += headers.Count;
            var isDamaged = false;
            foreach (var line in Unfold(headers))
            {
                if (After(HttpChallenges.LineName + ":", line) is { } logins)
                {
                    offered.AddRange(HttpChallenges.Read(logins));
                }
                else if (HttpChallenges.IsDamagedDigest(line))
                {
                    offered.Add(new(DigestChallenge.Scheme, null));
                }
                else if (
                    code != _wantsLogin
                    && After("Proxy-Authentication-Info:", line) is { } proof
                )
                {
                    isDamaged |= answer?.Check(proof) == false;
                }
            }
            if (isInterim)
            {
                continue;
            }
            if (code != _wantsLogin)
            {
                return new(ProxyResult.Connected, code, text, HasDamagedInfo: isDamaged);
            }
            if (DigestChallenge.BestOf(offered) is { } best)
            {
                return new(ProxyResult.WantsPassword, code, text, best);
            }
            return Has(offered, _basic)
                ? new(ProxyResult.WantsPassword, code, text)
                {
                    HasUnusableDigest = Has(offered, DigestChallenge.Scheme),
                }
                : new(ProxyResult.WantsOtherLogin, code, Join(offered));
        }
    }

    private static bool Has(IEnumerable<HttpChallenge> offered, string name) =>
        offered.Any(each => each.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads lines up to the empty one.</summary>
    private static async Task<List<string>> ReadHeadersAsync(ProxyStream stream, int most)
    {
        var lines = new List<string>();
        while (await stream.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 } line)
        {
            if (lines.Count == most)
            {
                throw new ProtocolException("The proxy's answer has too many lines.");
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// Joins a line that begins with a blank to the one before, with one blank between them (RFC 9112 Sec 5.2).
    /// In front of the first header such a line has no meaning (Sec 2.2).
    /// </summary>
    /// <exception cref="ProtocolException">A joined line is longer than a line may be.</exception>
    private static IEnumerable<string> Unfold(IEnumerable<string> lines)
    {
        string? whole = null;
        foreach (var line in lines)
        {
            if (line[0] is not (' ' or '\t'))
            {
                if (whole is not null)
                {
                    yield return whole;
                }
                whole = line;
            }
            else if (whole is not null)
            {
                whole = $"{whole.TrimEnd(' ', '\t')} {line.TrimStart(' ', '\t')}";
                if (whole.Length > ProxyStream.LongestLine)
                {
                    throw new ProtocolException("A line of the proxy's answer is too long.");
                }
            }
        }
        if (whole is not null)
        {
            yield return whole;
        }
    }

    private static string Join(IEnumerable<HttpChallenge> offered) =>
        string.Join(
            ", ",
            offered
                .Select(each => each.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(HttpChallenges.Most)
        );

    /// <summary>The value of a header line; null when it has another name.</summary>
    private static string? After(string name, string line) =>
        line.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? line[name.Length..] : null;

    /// <summary>Reads <c>HTTP/1.1 200 text</c> (RFC 9112 Sec 4); some proxies leave out the last blank.</summary>
    private static (int Code, string Text) ReadStatus(string line)
    {
        const string version = "HTTP/1.";
        const int codeAt = 9;
        const int codeEnd = codeAt + 3;
        if (
            line.Length < codeEnd
            || !line.StartsWith(version, StringComparison.Ordinal)
            || !char.IsAsciiDigit(line[version.Length])
            || line[codeAt - 1] != ' '
            || !line.AsSpan(codeAt, 3).ContainsOnlyDigits()
            || (line.Length > codeEnd && line[codeEnd] != ' ')
        )
        {
            throw new ProtocolException("The proxy's answer is not one of HTTP.");
        }
        return (
            int.Parse(line.AsSpan(codeAt, 3), NumberStyles.None, CultureInfo.InvariantCulture),
            WireReader.CleanLine(line[codeEnd..].Trim(), LongestText)
        );
    }

    private static bool ContainsOnlyDigits(this ReadOnlySpan<char> text) =>
        !text.ContainsAnyExceptInRange('0', '9');

    private static string Start(ProxyDestination host) =>
        $"{_method} {host.Authority} HTTP/1.1\r\nHost: {host.Authority}\r\n";

    private static Secret Write(ProxyDestination host, DigestAnswer answer, out int length)
    {
        var start = Start(host) + _authorization;
        var request = new Secret(start.Length + answer.Header.Length + 4);
        Encoding.ASCII.GetBytes(start, request.Span);
        answer.Header.Span.CopyTo(request.Span[start.Length..]);
        "\r\n\r\n"u8.CopyTo(request.Span[^4..]);
        length = request.Length;
        return request;
    }

    /// <summary>Writes the request into a buffer that is cleared: the login in it can be read by anyone.</summary>
    private static Secret Write(
        ProxyDestination host,
        string? user,
        SecretText? password,
        out int length
    )
    {
        var start = Start(host);
        if (password is null)
        {
            var plain = new Secret(Encoding.ASCII.GetBytes(start + "\r\n"));
            length = plain.Length;
            return plain;
        }
        start += $"{_authorization}{_basic} ";
        var name = user + ":";
        var login = Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(password.Span);
        var request = new Secret(start.Length + Base64.GetMaxEncodedToUtf8Length(login) + 4);
        var bytes = request.Span;
        Encoding.ASCII.GetBytes(start, bytes);
        var encoded = bytes[start.Length..];
        var at = Encoding.UTF8.GetBytes(name, encoded);
        Encoding.UTF8.GetBytes(password.Span, encoded[at..]);
        Base64.EncodeToUtf8InPlace(encoded, login, out var written);
        "\r\n\r\n"u8.CopyTo(encoded[written..]);
        length = start.Length + written + 4;
        return request;
    }
}
