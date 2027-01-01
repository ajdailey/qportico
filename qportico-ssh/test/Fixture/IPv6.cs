using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>IPv6 on this computer; many containers have none.</summary>
internal static class IPv6
{
    /// <summary>Skips the test where <c>::1</c> does not exist.</summary>
    internal static void SkipWhereMissing()
    {
        try
        {
            using var probe = new Socket(
                AddressFamily.InterNetworkV6,
                SocketType.Stream,
                ProtocolType.Tcp
            );
            probe.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
        }
        catch (SocketException e)
        {
            Assert.Skip($"This computer has no IPv6: {e.Message}");
        }
    }
}
