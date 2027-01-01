using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Proxy;

/// <summary>Bytes are in hexadecimal; port 2022 is 07E6.</summary>
public sealed class SocksProxyTests
{
    private const string _connected = "05000001C000020107E6";

    [Theory]
    [InlineData("mock.example", "030C6D6F636B2E6578616D706C65")]
    [InlineData("192.0.2.7", "01C0000207")]
    [InlineData("2001:db8::1", "0420010DB8000000000000000000000001")]
    public async Task Version_5_takes_a_name_or_an_address(string host, string address)
    {
        using var talk = Answer("0500" + _connected);

        Assert.Equal(new ProxyReply(ProxyResult.Connected), await AskAsync(talk, host: host));
        await talk.CheckNothingLostAsync();
        Assert.Equal($"050100050100{address}07E6", await SentAsync(talk));
    }

    [Theory]
    [InlineData("05000001C000020107E6", 1)]
    [InlineData("0500000420010DB800000000000000000000000107E6", int.MaxValue)]
    [InlineData("050000030004D2", int.MaxValue)]
    [InlineData("0500000303616263FFFF", 1)]
    public async Task Nothing_behind_the_answer_of_version_5_is_lost(string reply, int chunk)
    {
        using var talk = new Talk(Convert.FromHexString("0500" + reply), chunk);

        Assert.Equal(ProxyResult.Connected, (await AskAsync(talk)).Result);
        await talk.CheckNothingLostAsync();
    }

    [Fact]
    public async Task A_name_of_255_bytes_fits()
    {
        using var talk = Answer("0500" + _connected);

        await AskAsync(talk, host: new string('a', 255));

        Assert.StartsWith("05010005010003FF6161", await SentAsync(talk), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_goes_only_to_a_proxy_that_wants_it()
    {
        using var open = Answer("0500" + _connected);
        using var closed = Answer("05020100" + _connected);
        using var password = new SecretText("p\u00fc");
        using var watch = new SecretWatch();

        Assert.Equal(ProxyResult.Connected, (await AskAsync(open, "me", password)).Result);
        Assert.Equal(ProxyResult.Connected, (await AskAsync(closed, "me", password)).Result);

        const string request = "05010003" + "0C6D6F636B2E6578616D706C65" + "07E6";
        Assert.Equal("05020002" + request, await SentAsync(open));
        Assert.Equal("05020002" + "01026D650370C3BC" + request, await SentAsync(closed));
        Assert.Single(watch.Made);
        Assert.False(watch.HoldsAnything);
    }

    [Theory]
    [InlineData("0502", "me", null, ProxyResult.WantsPassword)]
    [InlineData("05020101", "me", "mock", ProxyResult.WantsPassword)]
    [InlineData("050201FF", "me", "mock", ProxyResult.WantsPassword)]
    [InlineData("05FF", null, null, ProxyResult.WantsPassword)]
    [InlineData("05FF", "me", null, ProxyResult.WantsOtherLogin)]
    public async Task A_login_that_is_missing_or_wrong_is_told_apart(
        string answer,
        string? user,
        string? text,
        object expected
    )
    {
        using var talk = Answer(answer);
        using var password = text is null ? null : new SecretText(text);

        Assert.Equal(expected, (await AskAsync(talk, user, password)).Result);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(255, true)]
    [InlineData(256, false)]
    public async Task A_password_of_version_5_has_1_to_255_bytes(int length, bool passes)
    {
        using var talk = Answer("05020100" + _connected);
        using var password = new SecretText(new string('a', length));

        if (passes)
        {
            Assert.Equal(ProxyResult.Connected, (await AskAsync(talk, "me", password)).Result);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => AskAsync(talk, "me", password));
        }
        // A password that does not fit is not sent in part.
        Assert.Equal(passes, (await SentAsync(talk)).Length > "05020002".Length);
    }

    [Theory]
    [InlineData("0501", 1)]
    [InlineData("05050001000000000000", 5)]
    [InlineData("05FF", 255)]
    public async Task A_refusal_of_version_5_has_its_code(string reply, int code)
    {
        // Some proxies close behind the code.
        using var talk = new Talk(Convert.FromHexString("0500" + reply), closes: true);

        Assert.Equal(new ProxyReply(ProxyResult.Refused, code), await AskAsync(talk));
    }

    [Theory]
    [InlineData("0400" + _connected)]
    [InlineData("050004000001C000020107E6")]
    [InlineData("4854")]
    [InlineData("0501")]
    [InlineData("0502")]
    [InlineData("0500040000")]
    [InlineData("0500050000020000")]
    public async Task What_is_no_answer_of_version_5_fails(string answer)
    {
        using var talk = Answer(answer);

        await Assert.ThrowsAsync<ProtocolException>(() => AskAsync(talk));
    }

    [Fact]
    public async Task What_is_no_answer_to_a_password_fails()
    {
        using var talk = Answer("05020500" + _connected);
        using var password = new SecretText("mock");

        await Assert.ThrowsAsync<ProtocolException>(() => AskAsync(talk, "me", password));
    }

    [Fact]
    public async Task An_answer_of_version_5_that_ends_early_fails()
    {
        var whole = Convert.FromHexString("05020100" + _connected);
        using var password = new SecretText("mock");
        for (var length = 0; length < whole.Length; length++)
        {
            using var talk = new Talk(whole[..length], closes: true);
            await Assert.ThrowsAsync<EndOfStreamException>(() => AskAsync(talk, "me", password));
        }
    }

    [Theory]
    [InlineData("mock.example", null, "040107E600000001006D6F636B2E6578616D706C6500")]
    [InlineData("mock.example", "me", "040107E6000000016D65006D6F636B2E6578616D706C6500")]
    [InlineData("192.0.2.7", "me", "040107E6C00002076D6500")]
    // As an address it would announce a name.
    [InlineData("0.0.0.7", null, "040107E60000000100302E302E302E3700")]
    public async Task Version_4a_takes_a_name_or_an_address(string host, string? user, string sent)
    {
        using var talk = Answer("005A07E6C0000201");

        Assert.Equal(new ProxyReply(ProxyResult.Connected), await Ask4Async(talk, host, user));
        await talk.CheckNothingLostAsync();
        Assert.Equal(sent, await SentAsync(talk));
    }

    [Theory]
    [InlineData("005B000000000000", 91)]
    [InlineData("005D000000000000", 93)]
    [InlineData("0000000000000000", 0)]
    public async Task A_refusal_of_version_4a_has_its_code(string answer, int code)
    {
        using var talk = Answer(answer);

        Assert.Equal(new ProxyReply(ProxyResult.Refused, code), await Ask4Async(talk));
    }

    [Fact]
    public async Task Version_4a_has_no_addresses_of_version_6()
    {
        using var talk = Answer("005A07E6C0000201");

        var e = await Assert.ThrowsAsync<SshException>(() => Ask4Async(talk, "2001:db8::1"));

        Assert.Equal(SshFailure.Unreachable, e.Failure);
        Assert.Empty(await SentAsync(talk));
    }

    [Fact]
    public async Task What_is_no_answer_of_version_4a_fails()
    {
        using var other = Answer("045A07E6C0000201");
        using var early = new Talk(Convert.FromHexString("005A07E6C00002"), closes: true);

        await Assert.ThrowsAsync<ProtocolException>(() => Ask4Async(other));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Ask4Async(early));
    }

    private static Talk Answer(string hex) => new(Convert.FromHexString(hex));

    private static async Task<string> SentAsync(Talk talk) =>
        Convert.ToHexString(await talk.SentAsync());

    private static Task<ProxyReply> AskAsync(
        Talk talk,
        string? user = null,
        SecretText? password = null,
        string host = "mock.example"
    ) =>
        Socks5Proxy
            .ConnectAsync(talk.Stream, ProxyDestination.Of(host, 2_022), user, password)
            .Bounded();

    private static Task<ProxyReply> Ask4Async(
        Talk talk,
        string host = "mock.example",
        string? user = null
    ) => Socks4Proxy.ConnectAsync(talk.Stream, ProxyDestination.Of(host, 2_022), user).Bounded();
}
