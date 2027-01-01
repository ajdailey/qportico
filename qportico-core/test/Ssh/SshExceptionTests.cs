using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.Ssh;

public sealed class SshExceptionTests
{
    /// <summary>Every property, so that a new one that <c>Copy</c> forgets fails here.</summary>
    [Fact]
    public void A_copy_has_every_value()
    {
        var cause = new IOException("mock");
        var original = new SshException(SshFailure.NoCommonAlgorithm, "mock detail", cause)
        {
            HostKey = new SshHostKey("mock-host", 22, "mock-type", "SHA256:mock"),
            RevokedAuthority = new SshHostKey("mock-host", 22, "mock-type", "SHA256:other"),
            HasAuthority = true,
            FilePath = "mock-path",
            Limit = TimeSpan.FromSeconds(3),
            HostVersion = "SSH-2.0-Mock",
            Mismatch = new SshMismatch(SshAlgorithmKind.Cipher, ["mock-cipher"], true),
            Proxy = new SshProxy(SshProxyKind.Http, "mock-proxy", 3128),
            ProxyAnswer = new SshProxyAnswer(403, "Forbidden"),
            ProxyCertificate = [SshProxyCertificateProblem.OtherName],
            LongestPassword = 255,
            HasSkippedKerberos = true,
            ProgramExit = new ProgramExit(3),
            ProgramErrors = "mock errors",
            JumpHost = new SshTarget("mock-jump", "me") { KnownHosts = [] },
        };

        var copy = original.Copy();

        Assert.NotSame(original, copy);
        Assert.Equal(original.Message, copy.Message);
        Assert.Same(cause, copy.InnerException);
        var own = typeof(SshException)
            .GetProperties()
            .Where(property => property.DeclaringType == typeof(SshException))
            .ToList();
        Assert.True(own.Count >= 6);
        Assert.All(own, property =>
        {
            Assert.NotNull(property.GetValue(original));
            Assert.Equal(property.GetValue(original), property.GetValue(copy));
        });
    }

    /// <summary>In a chain the host at which it failed is the one that counts.</summary>
    [Fact]
    public void The_first_jump_host_that_is_named_stays()
    {
        var failed = new SshTarget("mock-one", "me:flagword") { KnownHosts = [] };
        var original = new SshException(SshFailure.TimedOut, "mock detail")
        {
            Limit = TimeSpan.FromSeconds(3),
        };

        var named = original.At(failed);
        var again = named.At(new SshTarget("mock-two", "me") { KnownHosts = [] });

        Assert.Null(original.JumpHost);
        Assert.Same(failed, named.JumpHost);
        Assert.Equal("The jump host mock-one:22: mock detail", named.Message);
        Assert.Equal((original.Failure, original.Limit), (named.Failure, named.Limit));
        Assert.NotSame(named, again);
        Assert.Equal((named.Message, named.JumpHost), (again.Message, again.JumpHost));
    }
}
