using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Wire;

/// <summary>A valid message of a host and the parser that reads it.</summary>
/// <param name="Name">For the test's report.</param>
/// <param name="Bytes">The message.</param>
/// <param name="Parse">Reads it and throws away the result.</param>
internal sealed record HostMessage(string Name, byte[] Bytes, Action<byte[]> Parse)
{
    /// <summary>Shorter forms that are valid too, by their length.</summary>
    internal int[] AlsoValid { get; init; } = [];

    private static readonly byte[] _key = KeyBlobs.Ed25519(
        Vectors.Bytes("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a")
    );

    /// <summary>The base point of the curve.</summary>
    private static readonly byte[] _point = KeyBlobs.Ecdsa(
        "nistp256",
        Vectors.Bytes(
            """
            04 6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296
            4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5
            """
        )
    );

    private static readonly byte[] _certificate = Wired.Bytes(
        (ref w) =>
        {
            w.Text("ssh-ed25519-cert-v01@openssh.com");
            w.String(new byte[16]);
            w.Bytes(_key.AsSpan("ssh-ed25519".Length + 4));
            w.Bytes(new byte[8]);
            w.UInt32(2);
            w.Text("mock id");
            w.String(Wired.Strings("river"u8.ToArray(), "*.example"u8.ToArray()));
            w.Bytes(new byte[8]);
            w.Bytes([255, 255, 255, 255, 255, 255, 255, 255]);
            w.String(Wired.Strings("a"u8.ToArray(), "1"u8.ToArray()));
            w.String(Wired.Strings("b"u8.ToArray(), [], "c"u8.ToArray(), []));
            w.String([]);
            w.String(_key);
            w.String(KeyBlobs.Signature("ssh-ed25519", new byte[64]));
        }
    );

    /// <summary>One of each, for the tests that cut and change them.</summary>
    internal static IReadOnlyList<HostMessage> All { get; } =
    [
        new(
            "disconnect",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(1);
                    w.UInt32(11);
                    w.Text("bye");
                    w.Text("en");
                }
            ),
            bytes => Disconnect.Parse(bytes)
        )
        {
            AlsoValid = [5, 12],
        },
        new(
            "ignore",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(2);
                    w.Text("xx");
                }
            ),
            b => Ignore.Check(b)
        ),
        new(
            "unimplemented",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(3);
                    w.UInt32(9);
                }
            ),
            bytes => Unimplemented.Parse(bytes)
        ),
        new(
            "debug",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(4);
                    w.Boolean(true);
                    w.Text("note");
                    w.Text("");
                }
            ),
            bytes => DebugNote.Parse(bytes)
        ),
        new(
            "service accept",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(6);
                    w.Text("ssh-userauth");
                }
            ),
            bytes => Service.ParseAccept(bytes)
        ),
        new(
            "extension info",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(7);
                    w.UInt32(3);
                    w.Text("server-sig-algs");
                    w.Text("ssh-ed25519,rsa-sha2-512");
                    w.String([0, 1, 255]); // An unknown name can hold any byte.
                    w.String([0, 255]);
                    w.Text("publickey-hostbound@openssh.com");
                    w.Text("0");
                }
            ),
            bytes => ExtensionInfo.Parse(bytes)
        ),
        new("kexinit", KexInit(), bytes => KeyExchangeInit.Parse(bytes)),
        new("newkeys", [21], bytes => Payload.Empty(bytes, MessageType.NewKeys)),
        new(
            "kex reply",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(31);
                    w.String(_key);
                    w.String(new byte[32]);
                    w.String(KeyBlobs.Signature("ssh-ed25519", new byte[64]));
                }
            ),
            bytes => ExchangeReply.Parse(bytes)
        ),
        new(
            "login failure",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(51);
                    w.Text("publickey,password");
                    w.Boolean(false);
                }
            ),
            bytes => LoginFailure.Parse(bytes)
        ),
        new("login success", [52], bytes => Payload.Empty(bytes, MessageType.LoginSuccess)),
        new(
            "banner",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(53);
                    w.Text("Welcome\r\n");
                    w.Text("");
                }
            ),
            bytes => Banner.Parse(bytes)
        ),
        new(
            "key ok",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(60);
                    w.Text("ssh-ed25519");
                    w.String(_key);
                }
            ),
            bytes => PublicKeyOk.Parse(bytes)
        ),
        new(
            "password change",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(60);
                    w.Text("Expired");
                    w.Text("");
                }
            ),
            bytes => PasswordChangeRequest.Parse(bytes)
        ),
        new(
            "questions",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(60);
                    w.Text("Title");
                    w.Text("Instruction");
                    w.Text("");
                    w.UInt32(2);
                    w.Text("Code: ");
                    w.Boolean(true);
                    w.Text("PIN: ");
                    w.Boolean(false);
                }
            ),
            bytes => QuestionRequest.Parse(bytes)
        ),
        new(
            "kerberos response",
            [60, .. Wired.Strings(LoginRequests.KerberosMechanism.ToArray())],
            bytes => KerberosResponse.Check(bytes)
        ),
        new("kerberos token", [61, .. Wired.Strings([7, 8, 9])], bytes =>
            KerberosToken.Parse(bytes).ToArray()
        ),
        new(
            "kerberos error",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(64);
                    w.UInt32(851_968);
                    w.UInt32(7);
                    w.Text("clock skew");
                    w.Text("en");
                }
            ),
            bytes => KerberosError.Parse(bytes)
        ),
        new(
            "global request",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(80);
                    w.Text("keepalive@openssh.com");
                    w.Boolean(true);
                }
            ),
            bytes => GlobalRequest.Parse(bytes)
        ),
        new(
            "bound port",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(81);
                    w.UInt32(65_535);
                }
            ),
            bytes => ForwardedConnection.ParseBoundPort(bytes)
        ),
        new("request failure", [82], bytes => Payload.Empty(bytes, MessageType.RequestFailure)),
        new(
            "channel open",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(90);
                    w.Text("forwarded-tcpip");
                    w.UInt32(3);
                    w.UInt32(2_097_152);
                    w.UInt32(32_768);
                    w.Text("localhost");
                    w.UInt32(8_080);
                    w.Text("127.0.0.1");
                    w.UInt32(50_000);
                }
            ),
            bytes => ForwardedConnection.Parse(ChannelOpen.Parse(bytes).Data)
        ),
        new(
            "open confirmation",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(91);
                    w.UInt32(1);
                    w.UInt32(2);
                    w.UInt32(3);
                    w.UInt32(4);
                }
            ),
            bytes => ChannelOpenConfirmation.Parse(bytes)
        ),
        new(
            "open failure",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(92);
                    w.UInt32(1);
                    w.UInt32(2);
                    w.Text("refused");
                    w.Text("");
                }
            ),
            bytes => ChannelOpenFailure.Parse(bytes)
        ),
        new(
            "window adjust",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(93);
                    w.UInt32(1);
                    w.UInt32(uint.MaxValue);
                }
            ),
            bytes => WindowAdjust.Parse(bytes)
        ),
        new(
            "data",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(94);
                    w.UInt32(1);
                    w.Text("output");
                }
            ),
            bytes => ChannelData.Parse(bytes)
        ),
        new(
            "extended data",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(95);
                    w.UInt32(1);
                    w.UInt32(1);
                    w.Text("error");
                }
            ),
            bytes => ChannelData.Parse(bytes)
        ),
        .. new byte[] { 96, 97, 99, 100 }.Select(type => new HostMessage(
            $"channel signal {type}",
            [type, 0, 0, 0, 5],
            bytes => ChannelSignal.Parse(bytes, type)
        )),
        new(
            "exit status",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(98);
                    w.UInt32(1);
                    w.Text("exit-status");
                    w.Boolean(false);
                    w.UInt32(3);
                }
            ),
            bytes => ProgramExit.ParseStatus(ChannelRequest.Parse(bytes).Data)
        ),
        new(
            "exit signal",
            Wired.Bytes(
                (ref w) =>
                {
                    w.Byte(98);
                    w.UInt32(1);
                    w.Text("exit-signal");
                    w.Boolean(false);
                    w.Text("TERM");
                    w.Boolean(true);
                    w.Text("ended");
                    w.Text("");
                }
            ),
            bytes => ProgramExit.ParseSignal(ChannelRequest.Parse(bytes).Data)
        ),
        new("public key", _key, bytes => PublicKey.Parse(bytes)),
        new("rsa key", KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(2_048)), bytes =>
            PublicKey.Parse(bytes)
        ),
        new("ecdsa key", _point, bytes => PublicKey.Parse(bytes)),
        new("certificate", _certificate, bytes => Certificate.Parse(bytes)),
        new("ed25519 signature", KeyBlobs.Signature("ssh-ed25519", new byte[64]), bytes =>
            VerifyAny(_key, "ssh-ed25519", bytes)
        ),
        new(
            "ecdsa signature",
            KeyBlobs.Signature(
                "ecdsa-sha2-nistp256",
                [.. Wired.Number([9, .. new byte[31]]), .. Wired.Number([8, .. new byte[31]])]
            ),
            bytes => VerifyAny(_point, "ecdsa-sha2-nistp256", bytes)
        ),
        new("text", "a\r\n\u001B[1m\u202E\u20AC\uD83D\uDE00"u8.ToArray(), CleanAny),
    ];

    /// <summary>The messages whose every shorter form is damaged, except those listed.</summary>
    internal static IEnumerable<HostMessage> Exact =>
        All.Where(message => message.Name != "text" && !message.Name.Contains("signature"));

    /// <summary>A key exchange offer with one name in each list.</summary>
    internal static byte[] KexInit(byte follows = 0) =>
        Wired.Bytes(
            (ref w) =>
            {
                w.Byte(20);
                w.Bytes(new byte[16]);
                w.Text("curve25519-sha256,kex-strict-s-v00@openssh.com");
                w.Text("ssh-ed25519");
                w.Text("aes256-ctr");
                w.Text("aes128-ctr");
                w.Text("hmac-sha2-256");
                w.Text("hmac-sha2-512");
                w.Text("none");
                w.Text("zlib");
                w.Text("");
                w.Text("en");
                w.Byte(follows);
                w.UInt32(0);
            }
        );

    private static void VerifyAny(byte[] key, string algorithm, byte[] signature)
    {
        var parsed = _parsed.GetOrAdd(key, static blob => PublicKey.Parse(blob));
        Signatures.Verify(parsed, algorithm, "data"u8, signature);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        byte[],
        PublicKey
    > _parsed = new();

    private static void CleanAny(byte[] bytes)
    {
        var text = WireReader.Clean(bytes, 100);
        Assert.True(text.Length <= 100);
        Assert.DoesNotContain(text, each => char.IsControl(each) && each is not ('\t' or '\n'));
    }
}
