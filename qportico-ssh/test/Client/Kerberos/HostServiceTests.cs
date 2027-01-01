using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Kerberos;

/// <summary>Which hosts have a service, and which tokens may go to them.</summary>
public sealed class HostServiceTests
{
    [Theory]
    [InlineData("host.mock.test", "host.mock.test")]
    [InlineData("Host_1.mock.test.", "Host_1.mock.test")]
    [InlineData("web", "web")]
    [InlineData("", null)]
    [InlineData(".", null)]
    [InlineData("127.0.0.1", null)]
    [InlineData("::1", null)]
    [InlineData("fe80::1%eth0", null)]
    [InlineData("host/other", null)]
    [InlineData("other@host", null)]
    [InlineData("ho st", null)]
    [InlineData("host\n", null)]
    [InlineData("h\u00F6st.mock.test", null)]
    public void Only_a_plain_name_has_a_service(string host, string? expected) =>
        Assert.Equal(expected, HostService.NameOf(host));

    [Fact]
    public void A_name_longer_than_DNS_allows_has_none()
    {
        Assert.NotNull(HostService.NameOf(new string('a', 253)));
        Assert.Null(HostService.NameOf(new string('a', 254)));
    }

    /// <summary>The first one is by a real library, the second by <see cref="ServiceToken"/>.</summary>
    [Fact]
    public void A_token_for_the_typed_name_passes()
    {
        HostService.Check(ServiceToken.Recorded, "HOST.mock.test");
        HostService.Check(ServiceToken.For("HOST", "host.mock.test"), "host.mock.test");
    }

    /// <summary>The library can have asked DNS, whose answers anyone on the way can change.</summary>
    [Theory]
    [InlineData("host", "real.mock.test")]
    [InlineData("host", "host.mock.test.evil.test")]
    [InlineData("cifs", "host.mock.test")]
    [InlineData("host", "host.mock.tes\u00F4")]
    [InlineData("host", "x\r\ny")]
    public void A_token_for_another_service_is_refused_with_both_names(string service, string name)
    {
        var e = Assert.Throws<IOException>(() =>
            HostService.Check(ServiceToken.For(service, name), "host.mock.test")
        );

        Assert.StartsWith($"The ticket is for {service}/", e.Message, StringComparison.Ordinal);
        Assert.Contains("not for host/host.mock.test.", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(e.Message, char.IsControl);
    }

    [Theory]
    [InlineData("one part")]
    [InlineData("three parts")]
    [InlineData("slash")]
    [InlineData("long part")]
    [InlineData("other mechanism")]
    [InlineData("other message")]
    [InlineData("ntlm")]
    [InlineData("more behind it")]
    [InlineData("empty")]
    public void What_is_no_request_for_one_host_is_refused(string kind)
    {
        const string name = "host.mock.test";
        string[] service = ["host", name];
        var token = kind switch
        {
            "one part" => ServiceToken.For("host/" + name),
            "three parts" => ServiceToken.For("host", name, "MOCK.TEST"),
            "slash" => ServiceToken.For("host/" + name, ""),
            "long part" => ServiceToken.For("host", new string('a', 1_025)),
            // SPNEGO, 1.3.6.1.5.5.2, behind which NTLM can stand.
            "other mechanism" => ServiceToken.Create(
                [0x06, 0x06, 0x2B, 0x06, 0x01, 0x05, 0x05, 0x02],
                1,
                service
            ),
            "other message" => ServiceToken.Create(LoginRequests.KerberosMechanism, 2, service),
            "ntlm" => "NTLMSSP\0\u0001\0\0\0"u8.ToArray(),
            "more behind it" => [.. ServiceToken.For(service), 0],
            _ => [],
        };

        var e = Assert.Throws<IOException>(() => HostService.Check(token, name));

        Assert.Equal("The system's Kerberos token cannot be read.", e.Message);
    }

    [Fact]
    public void A_damaged_token_gives_only_the_one_failure()
    {
        var mutator = new Mutator(
            Mutator.Seed,
            [ServiceToken.Recorded, ServiceToken.For("host", "host.mock.test")]
        );
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var token = mutator.Next();
            try
            {
                HostService.Check(token, "host.mock.test");
            }
            catch (IOException)
            {
                // The expected end.
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(token)}: {e}");
            }
        }
    }

    [Fact]
    public void The_buffer_for_the_system_never_grows()
    {
        using var writer = new SecretWriter(4);
        new byte[] { 1, 2 }.CopyTo(writer.GetSpan(2));
        writer.Advance(2);

        Assert.Equal([1, 2], writer.Written.ToArray());
        Assert.Equal(2, writer.GetSpan().Length);
        Assert.Throws<IOException>(() => writer.GetMemory(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(3));
        writer.Advance(2);
        Assert.Throws<IOException>(() => writer.GetMemory());
    }
}
