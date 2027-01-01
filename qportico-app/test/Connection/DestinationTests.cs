using QPortico.App.Connection;

namespace QPortico.App.Tests.Connection;

public sealed class DestinationTests
{
    [Theory]
    [InlineData("river", "river", null, null)]
    [InlineData("me@river", "river", "me", null)]
    [InlineData("me@river:2222", "river", "me", 2222)]
    [InlineData("a@b.example@river", "river", "a@b.example", null)]
    [InlineData("[2001:db8::1]:2222", "2001:db8::1", null, 2222)]
    [InlineData("me@[::1]", "::1", "me", null)]
    [InlineData("::1", "::1", null, null)]
    [InlineData("fe80::1%eth0", "fe80::1%eth0", null, null)]
    [InlineData("192.0.2.1:22", "192.0.2.1", null, 22)]
    public void A_destination_has_host_user_and_port(
        string text,
        string host,
        string? user,
        int? port
    ) => Assert.Equal(new Destination(host, user, port), Destination.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("me@")]
    [InlineData("@river")]
    [InlineData("river:")]
    [InlineData("river:0")]
    [InlineData("river:65536")]
    [InlineData("river:+22")]
    [InlineData("-oProxyCommand=x")]
    [InlineData("me@-river")]
    [InlineData("two words")]
    [InlineData("a,b")]
    [InlineData("*")]
    [InlineData("[river]:22")]
    [InlineData("[::1]22")]
    [InlineData("m\ne@river")]
    public void Anything_else_is_refused(string text) => Assert.Null(Destination.Parse(text));

    [Theory]
    [InlineData("me@river")]
    [InlineData("me@river:2222")]
    [InlineData("me@[::1]:2222")]
    [InlineData("::1")]
    public void The_text_reads_back(string text) =>
        Assert.Equal(text, Destination.Parse(text)!.ToString());

    [Theory]
    [InlineData("me:flagword@river", "river")]
    [InlineData("me:flagword@river:2222", "river:2222")]
    [InlineData("me:flagword@[::1]:2222", "[::1]:2222")]
    public void The_address_for_the_log_has_no_user(string text, string address) =>
        Assert.Equal(address, Destination.Parse(text)!.Address);

    /// <summary>A mark that turns the text around could show another host in a question.</summary>
    [Fact]
    public void A_user_from_a_file_cannot_forge_the_text() =>
        Assert.Equal("a_b@river", new Destination("river", "a\u202eb").ToString());
}
