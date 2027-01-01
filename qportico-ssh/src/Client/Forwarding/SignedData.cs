using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// Finds out what a signature would be good for. The host writes the data, so only a form that fits to its last
/// byte counts; everything else is <see cref="SshUnknownSigning"/>.
/// </summary>
internal static class SignedData
{
    private const string _login = "publickey";

    /// <summary>The login of OpenSSH that also covers the key of the host it is for.</summary>
    private const string _boundLogin = "publickey-hostbound-v00@openssh.com";

    /// <summary>The sizes of the hashes that make a session's identifier.</summary>
    internal const int ShortestSession = 20;
    internal const int LongestSession = 64;

    /// <summary>Says what the data is.</summary>
    /// <param name="data">What to sign.</param>
    /// <param name="key">The key that is to sign it.</param>
    /// <param name="route">Has the host that a program named for the connection.</param>
    internal static SshSigningPurpose Explain(
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> key,
        ForwardedRoute route
    )
    {
        try
        {
            return data.StartsWith("SSHSIG"u8) ? ReadSignature(data) : ReadLogin(data, key, route);
        }
        catch (ProtocolException)
        {
            return new SshUnknownSigning();
        }
    }

    /// <summary>RFC 4252 Sec 7.</summary>
    private static SshSigningPurpose ReadLogin(
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> key,
        ForwardedRoute route
    )
    {
        var reader = new WireReader(data);
        var session = reader.ReadString(LongestSession);
        var type = reader.ReadByte();
        var user = reader.ReadText();
        var service = reader.ReadName();
        var method = reader.ReadName();
        var isSigned = reader.ReadBoolean();
        reader.ReadName(); // The algorithm. The agent signs by the one the request names.
        var named = reader.ReadString(WireLimits.Certificate);
        var host =
            method == _boundLogin ? HostKey(reader.ReadString(WireLimits.Certificate)) : null;
        reader.End();
        return
            session.Length >= ShortestSession
            && type == MessageType.LoginRequest
            && service == "ssh-connection"
            && method is _login or _boundLogin
            && isSigned
            && named.SequenceEqual(key)
            ? new SshLoginSigning(user, host)
            {
                ClaimedKey = host is null ? route.HostOf(session) : null,
            }
            : new SshUnknownSigning();
    }

    /// <summary>The format of <c>ssh-keygen -Y sign</c>.</summary>
    private static SshSigningPurpose ReadSignature(ReadOnlySpan<byte> data)
    {
        var reader = new WireReader(data["SSHSIG"u8.Length..]);
        var space = reader.ReadText();
        reader.ReadString(); // Reserved.
        var hash = reader.ReadName();
        var length = reader.ReadString().Length;
        reader.End();
        return space.Length > 0 && (hash, length) is ("sha256", 32) or ("sha512", 64)
            ? new SshDataSigning(space)
            : new SshUnknownSigning();
    }

    private static SshKeyName HostKey(ReadOnlySpan<byte> blob)
    {
        var key = ForwardedRoute.ReadHost(blob);
        return new SshKeyName(key.Type, key.Fingerprint);
    }
}
