using QPortico.Core.Security;
using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Wire;

/// <summary>The messages we send, field by field as the documents list them.</summary>
public sealed class OwnMessageTests
{
    private static readonly byte[] _user = Text("me");
    private static readonly byte[] _service = Text("ssh-connection");

    [Fact]
    public void Login_requests_follow_rfc_4252()
    {
        Same([50, .. _user, .. _service, .. Text("none")], (ref w) =>
            LoginRequests.WriteNone(ref w, "me")
        );
        Same([50, .. _user, .. _service, .. Text("password"), 0, .. Text("mock-\u00E9")], (ref w) =>
            LoginRequests.WritePassword(ref w, "me", "mock-\u00E9")
        );
        Same(
            [50, .. _user, .. _service, .. Text("password"), 1, .. Text("old"), .. Text("new")],
            (ref w) => LoginRequests.WriteNewPassword(ref w, "me", "old", "new")
        );
    }

    [Fact]
    public void Questions_and_answers_follow_rfc_4256()
    {
        Same(
            [50, .. _user, .. _service, .. Text("keyboard-interactive"), .. Text(""), .. Text("")],
            (ref w) => LoginRequests.WriteInteractive(ref w, "me")
        );
        using var one = new SecretText("one");
        using var none = new SecretText("");
        Same([61, 0, 0, 0, 2, .. Text("one"), .. Text("")], (ref w) =>
            LoginRequests.WriteAnswers(ref w, [one, none])
        );
        Same([61, 0, 0, 0, 0], (ref w) => LoginRequests.WriteAnswers(ref w, []));
    }

    [Fact]
    public void A_login_by_key_follows_rfc_4252_and_the_host_bound_form()
    {
        byte[] end = [.. Text("ssh-ed25519"), 0, 0, 0, 2, 7, 8];
        Same([50, .. _user, .. _service, .. Text("publickey"), 0, .. end], (ref w) =>
            LoginRequests.WritePublicKey(ref w, "me", "ssh-ed25519", [7, 8], null, false)
        );
        Same([50, .. _user, .. _service, .. Text("publickey"), 1, .. end], (ref w) =>
            LoginRequests.WritePublicKey(ref w, "me", "ssh-ed25519", [7, 8], null, true)
        );
        var method = Text("publickey-hostbound-v00@openssh.com");
        Same([50, .. _user, .. _service, .. method, 1, .. end, 0, 0, 0, 1, 9], (ref w) =>
            LoginRequests.WritePublicKey(
                ref w,
                "me",
                "ssh-ed25519",
                [7, 8],
                (byte[])[9],
                signed: true
            )
        );
    }

    [Fact]
    public void A_login_by_Kerberos_follows_rfc_4462()
    {
        var method = Text("gssapi-with-mic");
        byte[] mechanism = [0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x12, 0x01, 0x02, 0x02];
        Same(
            [50, .. _user, .. _service, .. method, 0, 0, 0, 1, 0, 0, 0, 11, .. mechanism],
            (ref w) => LoginRequests.WriteKerberos(ref w, "me")
        );
        Same([0, 0, 0, 2, 8, 9, 50, .. _user, .. _service, .. method], (ref w) =>
            LoginRequests.WriteKerberosBinding(ref w, [8, 9], "me")
        );
        Same([61, 0, 0, 0, 1, 7], (ref w) => LoginRequests.WriteKerberosToken(ref w, [7]));
        Same([66, 0, 0, 0, 1, 7], (ref w) => LoginRequests.WriteKerberosMic(ref w, [7]));
    }

    [Fact]
    public void Transport_messages_follow_rfc_4253()
    {
        Same([1, 0, 0, 0, 11, .. Text("bye"), .. Text("")], (ref w) =>
            new Disconnect(Disconnect.ByApplication, "bye").Write(ref w)
        );
        Same([3, 0, 0, 0, 9], (ref w) => new Unimplemented(9).Write(ref w));
        Same([5, .. Text("ssh-userauth")], (ref w) => Service.WriteRequest(ref w, Service.Login));
    }

    [Fact]
    public void Channel_messages_follow_rfc_4254()
    {
        byte[] numbers = [0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3];
        Same([90, .. Text("session"), .. numbers, 5], (ref w) =>
            new ChannelOpen
            {
                Type = "session",
                Sender = 1,
                Window = 2,
                MaximumPacket = 3,
                Data = [5],
            }.Write(ref w)
        );
        Same([91, .. numbers, 0, 0, 0, 4], (ref w) =>
            new ChannelOpenConfirmation(1, 2, 3, 4).Write(ref w)
        );
        Same([92, 0, 0, 0, 1, 0, 0, 0, 3, .. Text("no"), .. Text("")], (ref w) =>
            new ChannelOpenFailure(1, ChannelOpenFailure.UnknownType, "no").Write(ref w)
        );
        Same([93, 0, 0, 0, 1, 0, 0, 0, 2], (ref w) => new WindowAdjust(1, 2).Write(ref w));
        Same([94, 0, 0, 0, 1, .. Text("ls")], (ref w) =>
            new ChannelData { Recipient = 1, Data = "ls"u8 }.Write(ref w)
        );
        Same([96, 0, 0, 0, 1], (ref w) => ChannelSignal.Write(ref w, MessageType.ChannelEof, 1));
        Same([80, .. Text("tcpip-forward"), 1, 6], (ref w) =>
            new GlobalRequest
            {
                Name = "tcpip-forward",
                WantReply = true,
                Data = [6],
            }.Write(ref w)
        );
    }

    [Fact]
    public void Channel_requests_follow_rfc_4254_and_rfc_8160()
    {
        Same([98, 0, 0, 0, 1, .. Text("shell"), 1], (ref w) =>
            new ChannelRequest
            {
                Recipient = 1,
                Type = "shell",
                WantReply = true,
            }.Write(ref w)
        );
        var screen = new TerminalSize(80, 24);
        byte[] size = [0, 0, 0, 80, 0, 0, 0, 24, 0, 0, 3, 32, 0, 0, 1, 224];
        Same([.. Text("xterm"), .. size, 0, 0, 0, 6, 42, 0, 0, 0, 1, 0], (ref w) =>
            SessionRequests.WriteTerminal(ref w, "xterm", screen, new CellPixels(10, 20))
        );
        Same(size, (ref w) => SessionRequests.WriteSize(ref w, screen, new CellPixels(10, 20)));
        Same([.. size[..8], .. new byte[8]], (ref w) =>
            SessionRequests.WriteSize(ref w, screen, default)
        );
        Same([0, 0, 3, 231, 0, 0, 3, 231, 0, 0, 255, 255, 0, 0, 255, 255], (ref w) =>
            SessionRequests.WriteSize(ref w, new TerminalSize(999, 999), new CellPixels(256, 256))
        );
        Same([.. Text("LANG"), .. Text("C.UTF-8")], (ref w) =>
            SessionRequests.WriteVariable(ref w, "LANG", "C.UTF-8")
        );
        Same(Text("ls"), (ref w) => SessionRequests.WriteCommand(ref w, "ls"));
        Same([.. Text("host"), 0, 0, 0, 80, .. Text("::1"), 0, 0, 0, 7], (ref w) =>
            new ForwardedConnection("host", 80, "::1", 7).Write(ref w)
        );
    }

    private static byte[] Text(string value) => Wired.Bytes((ref w) => w.Text(value));

    private static void Same(byte[] expected, Writing write) =>
        Assert.Equal(expected, Wired.Bytes(write));
}
