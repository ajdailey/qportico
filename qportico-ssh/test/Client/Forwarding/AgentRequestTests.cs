using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>Which requests of a host are understood.</summary>
public sealed class AgentRequestTests
{
    [Fact]
    public void A_list_and_a_signature_are_understood()
    {
        var sign = AgentRequest.Parse(AgentMessages.Sign([1, 2], [3, 4, 5], AgentRequest.Sha512))!;

        Assert.Null(AgentRequest.Parse(AgentMessages.List)!.Key);
        Assert.Equal([1, 2], sign.Key!.Value.ToArray());
        Assert.Equal([3, 4, 5], sign.Data.ToArray());
        Assert.Equal(AgentRequest.Sha512, sign.Flags);
        Assert.DoesNotContain("3", $"{sign}".Replace("sign 3 bytes", ""));
    }

    /// <summary>Every other type, those to add, remove and lock keys and all extensions included.</summary>
    [Fact]
    public void All_others_are_not()
    {
        var sign = AgentMessages.Sign([1], [2]);
        byte[][] damaged =
        [
            [],
            [.. AgentMessages.List, 0],
            [.. sign, 0],
            .. Enumerable.Range(0, sign.Length).Select(cut => sign[..cut]),
        ];

        Assert.All(damaged, each => Assert.Null(AgentRequest.Parse(each)));
        for (var type = 0; type <= byte.MaxValue; type++)
        {
            if (type is not (11 or 13))
            {
                Assert.Null(AgentRequest.Parse(new[] { (byte)type }));
                Assert.Null(AgentRequest.Parse(new[] { (byte)type }.Concat(sign[1..]).ToArray()));
            }
        }
    }

    [Fact]
    public void A_bind_is_understood_whole_only()
    {
        using var host = TestKey.Ecdsa();
        var bind = AgentMessages.Bind(host, isForwarded: true);

        var binding = AgentRequest.Parse(bind)!.Binding!;

        Assert.Equal(host.Blob, binding.HostKey.ToArray());
        Assert.Equal(AgentMessages.Session, binding.SessionId.ToArray());
        Assert.True(binding.IsForwarded);
        Assert.Equal("bind", $"{AgentRequest.Parse(bind)}");
        byte[][] damaged =
        [
            [.. bind, 0],
            .. Enumerable.Range(1, bind.Length - 1).Select(cut => bind[..cut]),
        ];
        Assert.All(damaged, each => Assert.Null(AgentRequest.Parse(each)));
    }

    /// <summary>An extension of another name can mean something else by the same parts.</summary>
    [Fact]
    public void No_other_extension_is_a_bind()
    {
        using var host = TestKey.Ecdsa();
        var bind = AgentMessages.Bind(host);
        // The first letter, behind the type and a length.
        bind[5] = (byte)'S';

        Assert.Null(AgentRequest.Parse(bind));
        Assert.False(AgentRequest.IsBind(bind));
        Assert.False(AgentRequest.IsBind(AgentMessages.List));
        Assert.False(AgentRequest.IsBind(AgentMessages.Sign([1], [2])));
    }

    [Theory]
    [InlineData(19, 1, 1, false)]
    [InlineData(20, 1, 1, true)]
    [InlineData(64, WireLimits.Certificate, WireLimits.Signature, true)]
    [InlineData(65, 1, 1, false)]
    [InlineData(32, WireLimits.Certificate + 1, 1, false)]
    [InlineData(32, 1, WireLimits.Signature + 1, false)]
    public void The_parts_of_a_bind_have_bounds(int session, int key, int signature, bool isTaken)
    {
        byte[] bind =
        [
            27,
            .. Wired.Strings(
                "session-bind@openssh.com"u8.ToArray(),
                new byte[key],
                new byte[session],
                new byte[signature]
            ),
            0,
        ];

        Assert.Equal(isTaken, AgentRequest.Parse(bind) is not null);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(1, false)]
    [InlineData(6, false)]
    [InlineData(8, false)]
    public void Only_the_flags_of_the_standard_are_taken(uint flags, bool isTaken) =>
        Assert.Equal(isTaken, AgentRequest.Parse(AgentMessages.Sign([1], [2], flags)) is not null);

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void A_key_has_a_bound(int over, bool isTaken) =>
        Assert.Equal(
            isTaken,
            AgentRequest.Parse(AgentMessages.Sign(new byte[WireLimits.Certificate + over], [2]))
                is not null
        );
}
