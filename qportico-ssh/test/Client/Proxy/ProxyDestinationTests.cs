using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Proxy;

namespace QPortico.Ssh.Tests.Client.Proxy;

public sealed class ProxyDestinationTests
{
    [Theory]
    [InlineData("mock.example", "mock.example:22", false)]
    [InlineData("mock_1-a.example.", "mock_1-a.example.:22", false)]
    [InlineData("192.0.2.7", "192.0.2.7:22", true)]
    [InlineData("2001:DB8::1", "[2001:db8::1]:22", true)]
    [InlineData("b\u00fccher.example", "xn--bcher-kva.example:22", false)]
    // The system reads these as addresses, which the user did not type.
    [InlineData("1", "1:22", false)]
    [InlineData("0x7f.1", "0x7f.1:22", false)]
    public void A_host_is_a_name_or_an_address(string host, string authority, bool isAddress)
    {
        var destination = ProxyDestination.Of(host, 22);

        Assert.Equal(authority, destination.Authority);
        Assert.Equal(isAddress, destination.Address is not null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("mock.example\r\nX: y")]
    [InlineData("mock.example\0")]
    [InlineData("user@mock.example")]
    [InlineData("mock/example")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:db8::1]:80")]
    [InlineData("fe80::1%eth0")]
    [InlineData("mock.example:80")]
    [InlineData("\u00fc..example")]
    public void A_host_no_proxy_can_take_fails(string host) => Fails(host, 22);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65_536)]
    public void A_port_no_proxy_can_take_fails(int port) => Fails("mock.example", port);

    [Fact]
    public void A_name_has_at_most_255_characters()
    {
        Assert.Equal(255, ProxyDestination.Of(new string('a', 255), 65_535).Name.Length);
        Fails(new string('a', 256), 22);
    }

    private static void Fails(string host, int port) =>
        Assert.Equal(
            SshFailure.Unreachable,
            Assert.Throws<SshException>(() => ProxyDestination.Of(host, port)).Failure
        );
}
