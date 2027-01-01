using QPortico.Core.Security;

namespace QPortico.Ssh.Client.Wire;

/// <summary>
/// Writes our login requests (RFC 4252, RFC 4256) for the service <c>ssh-connection</c>. Passwords
/// and answers go straight into the caller's buffer, which the caller clears after sending.
/// </summary>
internal static class LoginRequests
{
    /// <summary>The method by a Kerberos ticket.</summary>
    internal const string Kerberos = "gssapi-with-mic";

    /// <summary>The identifier of Kerberos 5 in DER (RFC 4121 Sec 1).</summary>
    internal static ReadOnlySpan<byte> KerberosMechanism =>
        [0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x12, 0x01, 0x02, 0x02];

    /// <summary>Asks which methods the host takes.</summary>
    internal static void WriteNone(ref WireWriter writer, string user) =>
        Start(ref writer, user, "none");

    internal static void WritePassword(
        ref WireWriter writer,
        string user,
        ReadOnlySpan<char> password
    )
    {
        Start(ref writer, user, "password");
        writer.Boolean(false);
        writer.Text(password);
    }

    internal static void WriteNewPassword(
        ref WireWriter writer,
        string user,
        ReadOnlySpan<char> oldPassword,
        ReadOnlySpan<char> newPassword
    )
    {
        Start(ref writer, user, "password");
        writer.Boolean(true);
        writer.Text(oldPassword);
        writer.Text(newPassword);
    }

    /// <summary>
    /// Asks for a login by Kerberos (RFC 4462 Sec 3.2). The integrity code covers the same fields without the
    /// mechanisms.
    /// </summary>
    /// <param name="writer">The target.</param>
    /// <param name="user">The user to log in.</param>
    internal static void WriteKerberos(ref WireWriter writer, string user)
    {
        Start(ref writer, user, Kerberos);
        writer.UInt32(1);
        writer.String(KerberosMechanism);
    }

    /// <summary>Writes what the integrity code covers (RFC 4462 Sec 3.5).</summary>
    internal static void WriteKerberosBinding(
        ref WireWriter writer,
        ReadOnlySpan<byte> sessionId,
        string user
    )
    {
        writer.String(sessionId);
        Start(ref writer, user, Kerberos);
    }

    internal static void WriteKerberosToken(ref WireWriter writer, ReadOnlySpan<byte> token)
    {
        writer.Byte(MessageType.KerberosToken);
        writer.String(token);
    }

    internal static void WriteKerberosMic(ref WireWriter writer, ReadOnlySpan<byte> mic)
    {
        writer.Byte(MessageType.KerberosMic);
        writer.String(mic);
    }

    /// <summary>Starts a login by questions; the host picks the way.</summary>
    internal static void WriteInteractive(ref WireWriter writer, string user)
    {
        Start(ref writer, user, "keyboard-interactive");
        writer.Text("");
        writer.Text("");
    }

    internal static void WriteAnswers(ref WireWriter writer, IReadOnlyList<SecretText> answers)
    {
        writer.Byte(MessageType.QuestionResponse);
        writer.UInt32((uint)answers.Count);
        foreach (var answer in answers)
        {
            writer.Text(answer.Span);
        }
    }

    /// <summary>
    /// Writes a login by key. With <paramref name="signed"/> the message needs the signature after
    /// it, as a string; what is signed is the session identifier as a string and then this message.
    /// </summary>
    /// <param name="writer">The target.</param>
    /// <param name="user">The user to log in.</param>
    /// <param name="algorithm">The signature algorithm.</param>
    /// <param name="key">The public key.</param>
    /// <param name="hostKey">
    /// For the host-bound method, the host key of this connection as the host sent it; null for the
    /// plain method.
    /// </param>
    /// <param name="signed">False to ask whether the host would take the key.</param>
    internal static void WritePublicKey(
        ref WireWriter writer,
        string user,
        string algorithm,
        ReadOnlySpan<byte> key,
        ReadOnlyMemory<byte>? hostKey,
        bool signed
    )
    {
        Start(
            ref writer,
            user,
            hostKey is null ? "publickey" : "publickey-hostbound-v00@openssh.com"
        );
        writer.Boolean(signed);
        writer.Text(algorithm);
        writer.String(key);
        if (hostKey is { } bound)
        {
            writer.String(bound.Span);
        }
    }

    private static void Start(ref WireWriter writer, string user, string method)
    {
        writer.Byte(MessageType.LoginRequest);
        writer.Text(user);
        writer.Text(Service.Connection);
        writer.Text(method);
    }
}
