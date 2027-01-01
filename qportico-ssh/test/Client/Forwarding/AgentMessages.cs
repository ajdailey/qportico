using System.Text;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>What a program on the host sends to the agent, and what it asks to sign.</summary>
internal static class AgentMessages
{
    /// <summary>The answer to everything that is not allowed.</summary>
    internal static readonly byte[] Refusal = [5];

    internal static readonly byte[] List = [11];

    internal static readonly byte[] Session = new byte[32];

    internal static byte[] Sign(byte[] key, byte[] data, uint flags = 0) =>
        [13, .. Wired.Strings(key, data), 0, 0, 0, (byte)flags];

    /// <summary>The data of a login (RFC 4252 Sec 7).</summary>
    /// <param name="key">The key that signs.</param>
    /// <param name="user">The user there.</param>
    /// <param name="host">The key of the host; null leaves it out, as before OpenSSH 8.9.</param>
    /// <param name="session">The identifier of the connection.</param>
    /// <param name="service">What the login is for.</param>
    /// <param name="method">The way to log in; null for the one that fits.</param>
    internal static byte[] Login(
        byte[] key,
        string user = "root",
        byte[]? host = null,
        byte[]? session = null,
        string service = "ssh-connection",
        string? method = null
    ) =>
        Wired.Bytes(
            (ref writer) =>
            {
                writer.String(session ?? Session);
                writer.Byte(50);
                writer.Text(user);
                writer.Text(service);
                writer.Text(
                    method ?? (host is null ? "publickey" : "publickey-hostbound-v00@openssh.com")
                );
                writer.Boolean(true);
                writer.Text("mock-algorithm");
                writer.String(key);
                if (host is not null)
                {
                    writer.String(host);
                }
            }
        );

    /// <summary>Names the next host, as its <c>ssh</c> does before it uses the agent.</summary>
    /// <param name="host">The key of that host.</param>
    /// <param name="session">The identifier of the connection to it.</param>
    /// <param name="signature">The host's; null for a good one.</param>
    /// <param name="isForwarded">Whether the agent is forwarded there too.</param>
    internal static byte[] Bind(
        TestKey host,
        byte[]? session = null,
        byte[]? signature = null,
        bool isForwarded = false
    ) =>
        [
            27,
            .. Wired.Strings(
                "session-bind@openssh.com"u8.ToArray(),
                host.Blob,
                session ?? Session,
                signature ?? host.Sign("ecdsa-sha2-nistp256", session ?? Session)
            ),
            (byte)(isForwarded ? 1 : 0),
        ];

    /// <summary>The data of <c>ssh-keygen -Y sign</c>.</summary>
    internal static byte[] File(string space = "git", string hash = "sha512", int length = 64) =>
        [
            .. "SSHSIG"u8,
            .. Wired.Strings(
                Encoding.UTF8.GetBytes(space),
                [],
                Encoding.UTF8.GetBytes(hash),
                new byte[length]
            ),
        ];

    /// <summary>Puts the length in front, as on the way to an agent.</summary>
    internal static byte[] Framed(byte[] message) => Wired.Strings(message);

    /// <summary>The keys in an answer to <see cref="List"/>, each with its comment.</summary>
    internal static List<(byte[] Blob, string Comment)> Keys(byte[] answer)
    {
        var reader = new WireReader(answer);
        Assert.Equal(12, reader.ReadByte());
        var keys = new List<(byte[], string)>();
        for (var left = reader.ReadUInt32(); left > 0; left--)
        {
            keys.Add((reader.ReadString().ToArray(), reader.ReadText()));
        }
        reader.End();
        return keys;
    }

    /// <summary>The signature in an answer.</summary>
    internal static byte[] Signature(byte[] answer)
    {
        var reader = new WireReader(answer);
        Assert.Equal(14, reader.ReadByte());
        var signature = reader.ReadString().ToArray();
        reader.End();
        return signature;
    }
}
