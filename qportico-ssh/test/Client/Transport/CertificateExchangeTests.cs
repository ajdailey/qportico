using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;
using Matching = QPortico.Ssh.Client.Transport.Negotiation;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>A host certificate in the key exchange: when it is offered, and what the host has to prove.</summary>
public sealed class CertificateExchangeTests : IDisposable
{
    private const string _plain = "ecdsa-sha2-nistp256";
    private const string _certified = "ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private readonly TestKey _authority = TestKey.Ecdsa();

    public void Dispose() => _authority.Dispose();

    [Fact]
    public void The_certificate_forms_go_before_the_plain_ones_and_the_weak_behind_all()
    {
        const string suffix = "-cert-v01@openssh.com";
        string[] strong =
        [
            "ecdsa-sha2-nistp384",
            "ssh-ed25519",
            "ecdsa-sha2-nistp256",
            "ecdsa-sha2-nistp521",
            "rsa-sha2-512",
            "rsa-sha2-256",
        ];

        Assert.Equal(
            [.. strong.Select(name => name + suffix), .. strong],
            Offers.Create(knownTypes: "ecdsa-sha2-nistp384").WithCertificates().HostKeys
        );
        Assert.Equal(
            [.. strong.Select(name => name + suffix), .. strong, "ssh-rsa" + suffix, "ssh-rsa"],
            Offers
                .Create(allowWeak: true, knownTypes: "ecdsa-sha2-nistp384")
                .WithCertificates()
                .HostKeys
        );
    }

    /// <summary>A known RSA key goes in front with SHA-2 only, although its SHA-1 name is offered too.</summary>
    [Fact]
    public void A_known_key_brings_no_weak_name_to_the_front()
    {
        var names = Offers
            .Create(allowWeak: true, knownTypes: "ssh-rsa")
            .WithCertificates("ssh-rsa")
            .HostKeys;

        Assert.Equal(["rsa-sha2-512", "rsa-sha2-256"], names.Take(2));
        Assert.Equal(["ssh-rsa-cert-v01@openssh.com", "ssh-rsa"], names.TakeLast(2));
    }

    /// <summary>The certified key signs, so a signature over SHA-1 stays a weak one.</summary>
    [Fact]
    public void A_weak_signature_under_a_certificate_is_reported()
    {
        using var rsa = TestKey.Rsa();
        var offers = Offers.Create(allowWeak: true).WithCertificates();
        var host = new Offers().ToInit(new byte[16]) with
        {
            HostKeys = ["ssh-rsa-cert-v01@openssh.com"],
        };

        var chosen = Matching.Match(offers, host);

        Assert.Equal(
            ["ssh-rsa"],
            Offers.FindWeak(chosen, PublicKey.Parse(rsa.Blob)).Select(weak => weak.Name)
        );
    }

    [Fact]
    public async Task The_certified_key_proves_the_host()
    {
        using var host = CreateHost();
        HostIdentity? decided = null;
        await using var attempt = Attempt(host, identity =>
        {
            decided = identity;
        });
        var playing = host.PlayAsync();

        var result = await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);

        Assert.Equal(host.ShownKey, decided!.Blob.ToArray());
        Assert.NotNull(decided.Certificate);
        Assert.Equal(host.OwnKey, result.HostKey.Blob.ToArray());
        Assert.Equal(_plain, result.HostKey.Type);
        Assert.Equal(_certified, result.Algorithms.HostKey);
    }

    [Theory]
    [InlineData("plain key for a certificate")]
    [InlineData("certificate for a plain key")]
    [InlineData("certificate of another type")]
    [InlineData("certificate of a key the host lacks")]
    [InlineData("certificate for a key on a token")]
    public async Task What_does_not_fit_the_agreement_is_refused(string what)
    {
        using var other = TestKey.Ecdsa();
        using var rsa = TestKey.Rsa();
        using var host = CreateHost(what == "certificate for a plain key" ? _plain : _certified);
        host.ShownKey = what switch
        {
            "plain key for a certificate" => null,
            "certificate for a plain key" => host.ShownKey,
            "certificate of another type" => new MockCertificate(rsa, _authority).Build(),
            "certificate for a key on a token" => new MockCertificate(
                Wired.Strings("sk-ssh-ed25519@openssh.com"u8.ToArray(), new byte[32], [1]),
                _authority
            ).Build(),
            _ => new MockCertificate(other, _authority).Build(),
        };
        await using var attempt = Attempt(host, _ => Assert.Fail("The user was asked."));
        var playing = host.PlayAsync();

        await Assert.ThrowsAnyAsync<ProtocolException>(() => attempt.ExchangeAsync().Bounded());

        await attempt.DisposeAsync();
        await ScriptedHost.EndedAsync(playing);
    }

    /// <summary>
    /// The certificate has expired meanwhile, which does not matter: the host is the one that was accepted.
    /// </summary>
    [Theory]
    [InlineData("same", true)]
    [InlineData("new certificate", false)]
    [InlineData("plain key", false)]
    public async Task New_keys_need_the_first_certificate_again(string shown, bool expected)
    {
        var time = new ManualTime { Start = DateTimeOffset.FromUnixTimeSeconds(1_000) };
        using var host = CreateHost();
        var mock = new MockCertificate(host.OwnKey, _authority) { Before = 1_010 };
        host.ShownKey = mock.Build();
        await using var attempt = Attempt(host, _ => { }, time);
        var playing = host.PlayAsync();
        await attempt.ExchangeAsync().Beside(playing);
        await attempt.RequestServiceAsync().Beside(playing);
        attempt.Link.LoggedIn();
        time.Advance(TimeSpan.FromSeconds(60));
        host.ShownKey = shown switch
        {
            "same" => host.ShownKey,
            "plain key" => null,
            _ => (mock with { Before = ulong.MaxValue }).Build(),
        };

        var reading = attempt.Link.ReadAsync(CancellationToken.None).AsTask();
        if (expected)
        {
            await host.RenewAsync();
            await host.SendAsync(OpenLink.Data(5));
            Assert.Equal(5, OpenLink.Number(await reading.Bounded()));
            return;
        }
        var renewing = host.RenewAsync();
        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        await attempt.DisposeAsync();
        await ScriptedHost.EndedAsync(renewing);
    }

    private ScriptedHost CreateHost(string algorithm = _certified)
    {
        var host = new ScriptedHost();
        host.Init = host.Init with { HostKeys = [algorithm] };
        host.ShownKey = new MockCertificate(host.OwnKey, _authority).Build();
        return host;
    }

    private static Attempt Attempt(
        ScriptedHost host,
        Action<HostIdentity> decide,
        TimeProvider? time = null
    ) =>
        new(host.Near, new Offers().WithCertificates())
        {
            Time = time ?? TimeProvider.System,
            Decide = (identity, _) =>
            {
                decide(identity);
                return Task.CompletedTask;
            },
        };
}
