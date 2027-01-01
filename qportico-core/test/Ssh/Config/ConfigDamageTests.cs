using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>A damaged line ends the attempt: going on could drop the way through a jump host.</summary>
public sealed class ConfigDamageTests
{
    [Theory]
    [InlineData("User a b")]
    [InlineData("User \"\"")]
    [InlineData("User")]
    [InlineData("User \"a")]
    [InlineData("User a%q")]
    [InlineData("User ${NOT_SET}")]
    [InlineData("User ${")]
    [InlineData("User %")]
    [InlineData("Port 0")]
    [InlineData("Port 65536")]
    [InlineData("Port ssh")]
    [InlineData("Hostname a;b")]
    [InlineData("Hostname -x")]
    [InlineData("Hostname %n")]
    [InlineData("HostKeyAlias a,b")]
    [InlineData("IdentitiesOnly on")]
    [InlineData("AddressFamily inet5")]
    [InlineData("ConnectTimeout 5x")]
    [InlineData("ConnectTimeout s")]
    [InlineData("ServerAliveInterval -5")]
    [InlineData("StrictHostKeyChecking maybe")]
    [InlineData("UserKnownHostsFile none ~/a")]
    [InlineData("UserKnownHostsFile a")]
    [InlineData("UserKnownHostsFile ~other/a")]
    [InlineData("RevokedHostKeys ${NOT_SET}/a")]
    [InlineData("IdentityFile ~/%q")]
    [InlineData("ProxyJump a,none")]
    [InlineData("ProxyJump a,,b")]
    [InlineData("ProxyJump a%C")]
    [InlineData("ProxyCommand")]
    [InlineData("ProxyUseFdpass yes\nProxyCommand nc")]
    [InlineData("LocalForward 0 h:1")]
    [InlineData("LocalForward 1:h:1")]
    [InlineData("LocalForward ::1:1 h:1")]
    [InlineData("LocalForward [a]:1 h:1")]
    [InlineData("LocalForward 1 h:0")]
    [InlineData("LocalForward 1 80")]
    [InlineData("DynamicForward 1 2")]
    [InlineData("SetEnv A")]
    [InlineData("SetEnv 1A=1")]
    [InlineData("SendEnv A=1")]
    [InlineData("Host")]
    [InlineData("Host other \"")]
    [InlineData("Host other\nHost \"")]
    [InlineData("Host other\nInclude \"")]
    [InlineData("Include")]
    [InlineData("Include ~other/a")]
    [InlineData("Include ~/${NOT_SET}")]
    [InlineData("Include ${EMPTY}")]
    [InlineData("User \"a\u0007b\"")]
    [InlineData("PreferredAuthentications \"\"")]
    [InlineData("ProxyCommand nc \uFFFD")]
    [InlineData("IdentityFile ~/${}")]
    [InlineData("IdentityAgent ~/%q")]
    [InlineData("LocalForward a;b:1 h:1")]
    [InlineData("LocalForward 1 a;b:1")]
    public async Task A_damaged_line_ends_the_attempt_and_is_named(string lines)
    {
        var failure = await Assert.ThrowsAsync<ConfigException>(() =>
            MockConfig
                .With("# first", lines)
                .ReadAsync(
                    MockConfig.Query() with
                    {
                        Environment = new Dictionary<string, string> { ["EMPTY"] = "" },
                    }
                )
        );

        Assert.Equal(ConfigProblem.Damaged, failure.Problem);
        Assert.Equal(MockConfig.UserFile, failure.Path);
        Assert.Equal(lines.Count(each => each == '\n') + 2, failure.Line);
    }

    /// <summary>OpenSSH stops there, but the line says nothing about this host.</summary>
    [Fact]
    public async Task A_damaged_value_for_another_host_does_no_harm() =>
        Assert.Equal(
            "me2",
            (await MockConfig.For("x", "Host other", "Port zz", "Host *", "User me2")).User
        );
}
