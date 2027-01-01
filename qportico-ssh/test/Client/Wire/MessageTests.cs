using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Wire;

/// <summary>What the messages mean, and which are refused.</summary>
public sealed class MessageTests
{
    public static TheoryData<string> Exact => new(HostMessage.Exact.Select(each => each.Name));

    [Theory]
    [MemberData(nameof(Exact))]
    public void A_message_that_ends_anywhere_else_is_refused(string name)
    {
        var message = HostMessage.All.Single(each => each.Name == name);
        message.Parse(message.Bytes);

        for (var length = 0; length < message.Bytes.Length; length++)
        {
            var part = message.Bytes[..length];
            if (message.AlsoValid.Contains(length))
            {
                message.Parse(part);
            }
            else
            {
                Assert.Throws<ProtocolException>(() => message.Parse(part));
            }
        }
        // Two messages allow data of a type we do not know after them.
        if (name is not ("global request" or "open confirmation"))
        {
            Assert.Throws<ProtocolException>(() => message.Parse([.. message.Bytes, 0]));
        }
    }

    [Theory]
    [MemberData(nameof(Exact))]
    public void A_message_of_another_type_is_refused(string name)
    {
        var message = HostMessage.All.Single(each => each.Name == name);
        byte[] other = [200, .. message.Bytes.AsSpan(1)];
        Assert.Throws<ProtocolException>(() => message.Parse(other));
    }

    [Fact]
    public void Kexinit_keeps_each_list_in_its_place_and_writes_the_same_bytes()
    {
        var bytes = HostMessage.KexInit(follows: 1);

        var message = KeyExchangeInit.Parse(bytes);

        Assert.Equal(["curve25519-sha256", "kex-strict-s-v00@openssh.com"], message.KeyExchanges);
        Assert.Equal(["ssh-ed25519"], message.HostKeys);
        Assert.Equal(["aes256-ctr"], message.CiphersToHost);
        Assert.Equal(["aes128-ctr"], message.CiphersToClient);
        Assert.Equal(["hmac-sha2-256"], message.MacsToHost);
        Assert.Equal(["hmac-sha2-512"], message.MacsToClient);
        Assert.Equal(["none"], message.CompressionToHost);
        Assert.Equal(["zlib"], message.CompressionToClient);
        Assert.True(message.FirstPacketFollows);
        Assert.False(KeyExchangeInit.Parse(HostMessage.KexInit()).FirstPacketFollows);
        // We send no language, so only that list differs.
        var written = Wired.Bytes((ref writer) => message.Write(ref writer));
        Assert.Equal([.. bytes[..^11], .. new byte[4], .. bytes[^5..]], written);
    }

    [Fact]
    public void The_exchange_reply_keeps_its_three_fields()
    {
        var bytes = Wired.Bytes(
            (ref writer) =>
            {
                writer.Byte(31);
                writer.String([1]);
                writer.String([2, 2]);
                writer.String([3, 3, 3]);
            }
        );
        var reply = ExchangeReply.Parse(bytes);

        Assert.Equal([1], reply.HostKey.ToArray());
        Assert.Equal([2, 2], reply.PublicValue.ToArray());
        Assert.Equal([3, 3, 3], reply.Signature.ToArray());
        Assert.Equal(
            [30, 0, 0, 0, 2, 8, 9],
            Wired.Bytes((ref writer) => ExchangeReply.WriteInit(ref writer, [8, 9]))
        );
    }

    [Theory]
    [InlineData(32_769, 1, 1)]
    [InlineData(1, 2_050, 1)]
    [InlineData(1, 1, 4_097)]
    public void A_field_of_the_exchange_reply_over_its_bound_is_refused(
        int key,
        int value,
        int signature
    )
    {
        Parse(Math.Min(key, 32_768), Math.Min(value, 2_049), Math.Min(signature, 4_096));
        Assert.Throws<ProtocolException>(() => Parse(key, value, signature));

        static void Parse(params int[] sizes) =>
            ExchangeReply.Parse([31, .. Wired.Strings([.. sizes.Select(size => new byte[size])])]);
    }

    [Fact]
    public void Extensions_are_read_and_unknown_ones_skipped()
    {
        var info = ExtensionInfo.Parse(Find("extension info"));
        Assert.Equal(["ssh-ed25519", "rsa-sha2-512"], info.SignatureAlgorithms);
        Assert.True(info.HostBoundLogin);

        var none = ExtensionInfo.Parse([7, 0, 0, 0, 0]);
        Assert.Null(none.SignatureAlgorithms);
        Assert.False(none.HostBoundLogin);

        // A later version is another method.
        byte[] later =
        [
            7,
            0,
            0,
            0,
            1,
            .. Wired.Strings("publickey-hostbound@openssh.com"u8.ToArray(), [0x31]),
        ];
        Assert.False(ExtensionInfo.Parse(later).HostBoundLogin);
        Assert.Throws<ProtocolException>(() => ExtensionInfo.Parse([7, 255, 255, 255, 255]));
    }

    [Fact]
    public void Texts_are_cleaned_and_cut()
    {
        var text = "\u001B]0;x" + new string('a', 20_000);
        var banner = Banner.Parse([53, .. Texts(text, "")]);
        Assert.Equal(16_384, banner.Text.Length);
        Assert.StartsWith("\uFFFD]0;x", banner.Text, StringComparison.Ordinal);

        Assert.Equal(1_024, Disconnect.Parse([1, 0, 0, 0, 2, .. Texts(text)]).Description.Length);
        Assert.Equal(1_024, DebugNote.Parse([4, 0, .. Texts(text, "")]).Text.Length);
        Assert.Equal(4_096, PasswordChangeRequest.Parse([60, .. Texts(text, "")]).Prompt.Length);
        byte[] failure = [92, .. new byte[8], .. Texts(text, "")];
        Assert.Equal(1_024, ChannelOpenFailure.Parse(failure).Description.Length);
        var exit = ProgramExit.ParseSignal([.. Texts("TE\nRM"), 0, .. Texts("", "")]);
        Assert.Equal("TE\uFFFDRM", exit.Signal);
        Assert.Null(exit.Status);
    }

    [Fact]
    public void Questions_keep_their_order_and_stay_under_their_bounds()
    {
        var request = QuestionRequest.Parse(Find("questions"));
        Assert.Equal("Title", request.Title);
        Assert.Equal("Instruction", request.Instruction);
        Assert.Equal(
            [new Question("Code: ", true), new Question("PIN: ", false)],
            request.Questions
        );

        Assert.Equal(32, QuestionRequest.Parse(Ask(32, 4_096)).Questions.Count);
        Assert.Throws<ProtocolException>(() => QuestionRequest.Parse(Ask(33, 1)));
        Assert.Throws<ProtocolException>(() => QuestionRequest.Parse(Ask(1, 4_097)));
        // The count alone must not reserve memory.
        byte[] claim = [60, .. new byte[12], 255, 255, 255, 255];
        Assert.Throws<ProtocolException>(() => QuestionRequest.Parse(claim));

        static byte[] Ask(int count, int size) =>
            Wired.Bytes(
                (ref writer) =>
                {
                    writer.Byte(60);
                    writer.Bytes(new byte[12]);
                    writer.UInt32((uint)count);
                    for (var i = 0; i < count; i++)
                    {
                        writer.String(new byte[size]);
                        writer.Boolean(false);
                    }
                }
            );
    }

    [Fact]
    public void Channel_messages_keep_their_fields()
    {
        var open = ChannelOpen.Parse(Find("channel open"));
        Assert.Equal("forwarded-tcpip", open.Type);
        Assert.Equal((3u, 2_097_152u, 32_768u), (open.Sender, open.Window, open.MaximumPacket));
        Assert.Equal(
            new ForwardedConnection("localhost", 8_080, "127.0.0.1", 50_000),
            ForwardedConnection.Parse(open.Data)
        );

        var confirmation = ChannelOpenConfirmation.Parse(Find("open confirmation"));
        Assert.Equal(new ChannelOpenConfirmation(1, 2, 3, 4), confirmation);
        // Data of a channel type can follow.
        Assert.Equal(
            confirmation,
            ChannelOpenConfirmation.Parse([.. Find("open confirmation"), 1, 2])
        );
        Assert.Equal(
            new ChannelOpenFailure(1, 2, "refused"),
            ChannelOpenFailure.Parse(Find("open failure"))
        );
        Assert.Equal(new WindowAdjust(1, uint.MaxValue), WindowAdjust.Parse(Find("window adjust")));

        var data = ChannelData.Parse(Find("data"));
        Assert.Null(data.Kind);
        Assert.Equal("output"u8, data.Data);
        var error = ChannelData.Parse(Find("extended data"));
        Assert.Equal(ChannelData.ErrorOutput, error.Kind);
        Assert.Equal("error"u8, error.Data);
        Assert.Equal(1u, error.Recipient);

        var status = ChannelRequest.Parse(Find("exit status"));
        Assert.Equal(ProgramExit.StatusType, status.Type);
        Assert.False(status.WantReply);
        Assert.Equal(new ProgramExit(3, null), ProgramExit.ParseStatus(status.Data));
        var signal = ChannelRequest.Parse(Find("exit signal"));
        Assert.Equal(ProgramExit.SignalType, signal.Type);
        Assert.Equal(new ProgramExit(null, "TERM"), ProgramExit.ParseSignal(signal.Data));
    }

    [Fact]
    public void Other_answers_keep_their_fields()
    {
        var failure = LoginFailure.Parse(Find("login failure"));
        Assert.Equal(["publickey", "password"], failure.Methods);
        Assert.False(failure.PartialSuccess);
        Assert.True(LoginFailure.Parse([51, 0, 0, 0, 0, 1]).PartialSuccess);
        Assert.Equal("ssh-ed25519", PublicKeyOk.Parse(Find("key ok")).Algorithm);
        Assert.Equal(11u, Disconnect.Parse(Find("disconnect")).Reason);
        Assert.Equal(9u, Unimplemented.Parse(Find("unimplemented")).Sequence);
        Assert.Equal("ssh-userauth", Service.ParseAccept(Find("service accept")));
        Assert.Equal(65_535, ForwardedConnection.ParseBoundPort(Find("bound port")));
        Assert.Throws<ProtocolException>(() =>
            ForwardedConnection.ParseBoundPort([81, 0, 1, 0, 0])
        );
        var request = GlobalRequest.Parse(Find("global request"));
        Assert.Equal("keepalive@openssh.com", request.Name);
        Assert.True(request.WantReply);
        Assert.True(request.Data.IsEmpty);
        Assert.Equal(5u, ChannelSignal.Parse([97, 0, 0, 0, 5], MessageType.ChannelClose));
    }

    internal static byte[] Find(string name) =>
        HostMessage.All.Single(message => message.Name == name).Bytes;

    private static byte[] Texts(params string[] texts) =>
        Wired.Bytes(
            (ref writer) =>
            {
                foreach (var text in texts)
                {
                    writer.Text(text);
                }
            }
        );
}
