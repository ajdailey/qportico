using QPortico.Core.Ssh;

namespace QPortico.Core.Tests.Ssh;

public sealed class HostNameTests
{
    /// <summary>The system takes any text for the name of an interface behind the percent sign.</summary>
    [Theory]
    [InlineData("fe80::1%eth0.100", true)]
    [InlineData("fe80::1%br-lan_2", true)]
    [InlineData("fe80::1%7", true)]
    [InlineData("fe80::1%mock host", false)]
    [InlineData("fe80::1%mock\nlake", false)]
    [InlineData("fe80::1%mock,lake", false)]
    [InlineData("fe80::1%*", false)]
    [InlineData("fe80::1%alice:flagword@mock", false)]
    public void The_interface_of_an_address_is_a_plain_name(string host, bool isHost) =>
        Assert.Equal((isHost, isHost), (HostName.IsHost(host), HostName.IsIPv6(host)));
}
