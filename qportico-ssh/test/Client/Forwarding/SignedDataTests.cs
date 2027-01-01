using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>What the user is told a signature is good for. The host writes the data.</summary>
public sealed class SignedDataTests
{
    [Fact]
    public void A_login_names_the_user_and_the_host_where_it_can()
    {
        using var key = TestKey.Ecdsa();
        using var host = TestKey.Rsa();
        var name = new SshKeyName("ssh-rsa", PublicKey.FingerprintOf(host.Blob));

        Assert.Equal(
            new SshLoginSigning("root", null),
            Explain(AgentMessages.Login(key.Blob), key)
        );
        Assert.Equal(
            new SshLoginSigning("root", name),
            Explain(AgentMessages.Login(key.Blob, host: host.Blob), key)
        );
        // A certificate stands for the key it is for.
        Assert.Equal(
            new SshLoginSigning("root", name),
            Explain(
                AgentMessages.Login(key.Blob, host: new MockCertificate(host, key).Build()),
                key
            )
        );
    }

    [Theory]
    [InlineData("sha256", 32)]
    [InlineData("sha512", 64)]
    public void A_signed_file_names_its_kind(string hash, int length)
    {
        using var key = TestKey.Ecdsa();

        Assert.Equal(
            new SshDataSigning("git"),
            Explain(AgentMessages.File(hash: hash, length: length), key)
        );
    }

    /// <summary>A form that nearly fits must not get the milder question.</summary>
    [Fact]
    public void Everything_else_is_unknown()
    {
        using var key = TestKey.Ecdsa();
        using var other = TestKey.Ecdsa();
        var login = AgentMessages.Login(key.Blob);
        var bound = AgentMessages.Login(key.Blob, host: other.Blob);
        var file = AgentMessages.File();
        byte[] noSignature = [.. login];
        // Behind the session, the type, the user, the service and the method.
        noSignature[4 + 32 + 1 + 4 + 4 + 4 + 14 + 4 + 9] = 0;
        byte[] otherType = [.. login];
        otherType[4 + 32] = 51;
        (string Name, byte[] Data)[] cases =
        [
            ("empty", []),
            ("other key", AgentMessages.Login(other.Blob)),
            ("other service", AgentMessages.Login(key.Blob, service: "mock")),
            ("other method", AgentMessages.Login(key.Blob, method: "password")),
            (
                "bound without a host",
                AgentMessages.Login(key.Blob, method: "publickey-hostbound-v00@openssh.com")
            ),
            (
                "a host without bound",
                AgentMessages.Login(key.Blob, host: other.Blob, method: "publickey")
            ),
            ("damaged host", AgentMessages.Login(key.Blob, host: [1, 2, 3])),
            ("short session", AgentMessages.Login(key.Blob, session: new byte[19])),
            ("long session", AgentMessages.Login(key.Blob, session: new byte[65])),
            ("not signed", noSignature),
            ("other message", otherType),
            ("no kind", AgentMessages.File(space: "")),
            ("other hash", AgentMessages.File(hash: "sha1")),
            ("other length", AgentMessages.File(length: 32)),
            ("login and more", [.. login, 0]),
            ("bound login and more", [.. bound, 0]),
            ("file and more", [.. file, 0]),
            .. new[] { login, bound, file }.SelectMany(whole =>
                Enumerable.Range(0, whole.Length).Select(cut => ($"cut at {cut}", whole[..cut]))
            ),
        ];

        Assert.All(cases, each =>
            Assert.True(Explain(each.Data, key) is SshUnknownSigning, each.Name)
        );
    }

    [Theory]
    [InlineData(20)]
    [InlineData(64)]
    public void Every_size_of_a_session_identifier_is_taken(int size)
    {
        using var key = TestKey.Ecdsa();

        Assert.IsType<SshLoginSigning>(
            Explain(AgentMessages.Login(key.Blob, session: new byte[size]), key)
        );
    }

    private static SshSigningPurpose Explain(byte[] data, TestKey key) =>
        SignedData.Explain(data, key.Blob, new ForwardedRoute(default));
}
