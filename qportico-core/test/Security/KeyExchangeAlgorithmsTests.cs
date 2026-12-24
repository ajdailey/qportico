using QPortico.Core.Security;

namespace QPortico.Core.Tests.Security;

public sealed class KeyExchangeAlgorithmsTests
{
    [Theory]
    [InlineData("mlkem768x25519-sha256")]
    [InlineData("sntrup761x25519-sha512")]
    [InlineData("sntrup761x25519-sha512@openssh.com")]
    public void Hybrid_algorithms_are_post_quantum(string name) =>
        Assert.Equal(KeyExchangeProtection.HybridPostQuantum, KeyExchangeAlgorithms.Classify(name));

    [Theory]
    [InlineData("curve25519-sha256")]
    [InlineData("diffie-hellman-group14-sha256")]
    [InlineData("MLKEM768X25519-SHA256")]
    [InlineData("mlkem768-made-up")]
    [InlineData("")]
    public void Any_other_name_is_classical(string name) =>
        Assert.Equal(KeyExchangeProtection.Classical, KeyExchangeAlgorithms.Classify(name));
}
