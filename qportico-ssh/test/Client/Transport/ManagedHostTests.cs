using Microsoft.DevTunnels.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// Another implementation of the host's side, on every system. It has no strict key exchange.
/// </summary>
public sealed class ManagedHostTests
{
    /// <summary>
    /// What the host offers depends on the system: on macOS it has no GCM. So the test reads its offer
    /// and proves that each name both sides have works, and that the others fail as missing.
    /// </summary>
    [Fact]
    public async Task Every_algorithm_the_library_has_leads_to_an_accepted_service()
    {
        await using var host = new ManagedHost(new HostBehavior { AllAlgorithms = true });
        var offer = await ReadOfferAsync(host.Port);
        string[] names = [.. offer.KeyExchanges, .. offer.CiphersToHost, .. offer.MacsToHost];
        var all = Interop.Each(hostKeys: false).Concat(Interop.EachWeak(hostKeys: false)).ToList();

        var missing = await Interop.TryAsync(host.Port, all);

        Assert.Equal(all.Select(each => each.Name).Except(names), missing);
        // So that it proves something on every system: one of each kind.
        var ours = new Offers();
        Assert.NotEmpty(ours.KeyExchanges.Intersect(names));
        Assert.Contains("aes256-ctr", names);
        Assert.NotEmpty(ours.Macs.Intersect(names));
        Assert.Contains("aes256-cbc", names);
    }

    private static async Task<KeyExchangeInit> ReadOfferAsync(int port)
    {
        var dialed = await new Dialer(new TestLog(), TimeProvider.System)
            .DialAsync("127.0.0.1", port, TestSettings.Bound, CancellationToken.None)
            .Bounded();
        await using var stream = dialed.Stream;
        await Identification.ExchangeAsync(stream, new TestLog(), CancellationToken.None).Bounded();
        using var reader = new PacketReader(stream);
        var payload = await reader.ReadAsync(CancellationToken.None).AsTask().Bounded();
        return KeyExchangeInit.Parse(payload.Span);
    }

    [Theory]
    [InlineData("ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256")]
    [InlineData("ecdsa-sha2-nistp384", "ecdsa-sha2-nistp384")]
    [InlineData("ecdsa-sha2-nistp521", "ecdsa-sha2-nistp521")]
    [InlineData("rsa-sha2-256", "ssh-rsa")]
    [InlineData("rsa-sha2-512", "ssh-rsa")]
    public async Task Each_host_key_the_library_has_proves_itself(string name, string type)
    {
        var algorithm = name switch
        {
            "ecdsa-sha2-nistp256" => SshAlgorithms.PublicKey.ECDsaSha2Nistp256,
            "ecdsa-sha2-nistp384" => SshAlgorithms.PublicKey.ECDsaSha2Nistp384,
            "ecdsa-sha2-nistp521" => SshAlgorithms.PublicKey.ECDsaSha2Nistp521,
            "rsa-sha2-256" => SshAlgorithms.PublicKey.RsaWithSha256,
            _ => SshAlgorithms.PublicKey.RsaWithSha512,
        };
        await using var host = new ManagedHost(
            new HostBehavior { AllAlgorithms = true, KeyType = algorithm }
        );

        var result = await Interop.ConnectAsync(host.Port, new Offers { HostKeys = [name] });

        Assert.Equal(type, result.HostKey.Type);
        Assert.Equal(host.Fingerprint, result.HostKey.Fingerprint);
        Assert.False(result.Algorithms.Strict);
    }

    /// <summary>
    /// The library asks for new keys itself, and goes on with ours. It refuses to be asked ("Key
    /// exchange not started"), so what we begin has the tests with the scripted host only.
    /// </summary>
    [Fact]
    public async Task It_gets_new_keys_when_it_asks()
    {
        await using var host = new ManagedHost(
            new HostBehavior
            {
                AllAlgorithms = true,
                Password = "right",
                NewKeysAfter = 10_000,
            }
        );
        var dialed = await new Dialer(new TestLog(), TimeProvider.System)
            .DialAsync("127.0.0.1", host.Port, TestSettings.Bound, CancellationToken.None)
            .Bounded();
        var made = 0;
        await using var attempt = new Attempt(dialed.Stream)
        {
            CreateAgreement = name =>
            {
                made++;
                return Ssh.Client.Crypto.KeyAgreement.Create(name);
            },
        };
        await attempt.ExchangeAsync().Bounded();
        await attempt.RequestServiceAsync().Bounded();
        await SendAsync(
            static (ref writer, _) => LoginRequests.WritePassword(ref writer, "mock", "right")
        );
        Assert.Equal(MessageType.LoginSuccess, await ReadAsync());
        attempt.Link.LoggedIn();

        for (var i = 0; i < 60; i++)
        {
            await SendAsync(
                static (ref writer, _) =>
                    new GlobalRequest { Name = new string('x', 1_000), WantReply = true }.Write(
                        ref writer
                    )
            );
            Assert.Equal(MessageType.RequestFailure, await ReadAsync());
        }

        Assert.InRange(made, 3, 10);

        Task SendAsync(MessageWriter<int> write) =>
            attempt.Link.SendAsync(0, write, CancellationToken.None).AsTask().Bounded();

        async Task<byte> ReadAsync() =>
            (await attempt.Link.ReadAsync(CancellationToken.None).AsTask().Bounded()).Span[0];
    }
}
