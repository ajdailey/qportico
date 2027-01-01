using QPortico.Core.Ssh;

namespace QPortico.Core.Tests.Ssh;

public sealed class SshProxyTests
{
    [Theory]
    [InlineData(SshProxyKind.Http, "mock.example", "http://mock.example:3128")]
    [InlineData(SshProxyKind.Https, "mock.example", "https://mock.example:3128")]
    [InlineData(SshProxyKind.Socks5, "2001:db8::1", "socks5://[2001:db8::1]:3128")]
    [InlineData(SshProxyKind.Socks4a, "192.0.2.7", "socks4a://192.0.2.7:3128")]
    public void Its_text_has_no_user(SshProxyKind kind, string host, string text)
    {
        var proxy = new SshProxy(kind, host, 3128, "someone");

        Assert.Equal(text, proxy.ToString());
        Assert.Equal(
            ("someone", host, 3128, kind),
            (proxy.User, proxy.Host, proxy.Port, proxy.Kind)
        );
    }

    [Theory]
    [InlineData((SshProxyKind)4, "mock", 1, null)]
    [InlineData((SshProxyKind)(-1), "mock", 1, null)]
    [InlineData(SshProxyKind.Http, "", 1, null)]
    [InlineData(SshProxyKind.Http, "mock host", 1, null)]
    [InlineData(SshProxyKind.Http, "mock\nhost", 1, null)]
    [InlineData(SshProxyKind.Http, "alice:flagword@mock.example", 1, null)]
    [InlineData(SshProxyKind.Http, "alice@mock.example", 1, null)]
    [InlineData(SshProxyKind.Http, "mock.example:3128", 1, null)]
    [InlineData(SshProxyKind.Http, "http://mock.example", 1, null)]
    [InlineData(SshProxyKind.Http, "-mock", 1, null)]
    [InlineData(SshProxyKind.Http, "[2001:db8::1]", 1, null)]
    [InlineData(SshProxyKind.Http, "2001:db8::1%mock host", 1, null)]
    [InlineData(SshProxyKind.Http, "2001:db8::1%alice:flagword@mock", 1, null)]
    [InlineData(SshProxyKind.Http, "mock", 0, null)]
    [InlineData(SshProxyKind.Http, "mock", 65_536, null)]
    [InlineData(SshProxyKind.Http, "mock", 1, "")]
    [InlineData(SshProxyKind.Http, "mock", 1, "some:one")]
    [InlineData(SshProxyKind.Https, "mock", 1, "some:one")]
    [InlineData(SshProxyKind.Socks5, "mock", 1, "some\0one")]
    public void A_value_that_is_not_allowed_is_refused(
        SshProxyKind kind,
        string host,
        int port,
        string? user
    )
    {
        var refusal = Assert.Throws<ArgumentException>(() => new SshProxy(kind, host, port, user));

        Assert.DoesNotContain("flagword", refusal.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("alice", refusal.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_has_at_most_255_bytes()
    {
        var longest = new string('a', 253) + "\u00fc";

        Assert.Equal(longest, new SshProxy(SshProxyKind.Socks5, longest, 65_535, longest).User);
        Assert.Throws<ArgumentException>(() =>
            new SshProxy(SshProxyKind.Socks5, "mock", 1, longest + "a")
        );
        Assert.Throws<ArgumentException>(() => new SshProxy(SshProxyKind.Socks5, longest + "a", 1));
    }

    [Fact]
    public void Only_HTTP_forbids_a_colon_in_the_user_name() =>
        Assert.Equal("a:b", new SshProxy(SshProxyKind.Socks5, "mock", 1, "a:b").User);
}
