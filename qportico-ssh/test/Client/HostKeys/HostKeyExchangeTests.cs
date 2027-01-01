using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The decision within a key exchange.</summary>
public sealed class HostKeyExchangeTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly Questions _questions = new();

    private string KnownHosts => _folder.File("known_hosts");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_verified_key_is_asked_about_and_remembered()
    {
        using var host = new ScriptedHost();

        await ConnectAsync(host);

        var key = PublicKey.Parse(host.PublicKey, PublicKey.LeastRsaBits);
        Assert.Equal([$"trust {key.Fingerprint}"], _questions.Asked);
        Assert.Equal($"river {key.Line}\n", File.ReadAllText(KnownHosts));

        using var again = new ScriptedHost { ShownKey = host.PublicKey };
        await Assert.ThrowsAsync<ProtocolException>(() => ConnectAsync(again));
        Assert.Single(_questions.Asked);
    }

    /// <summary>
    /// A host that shows a key without having it raises no question, also when the key is a known one:
    /// the user would compare a true fingerprint with a false host.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_without_its_signature_is_not_asked_about(bool known)
    {
        if (known)
        {
            await File.WriteAllTextAsync(
                KnownHosts,
                $"river {MockKeys.P256.Line}\n",
                CancellationToken.None
            );
        }
        using var host = new ScriptedHost { ShownKey = MockKeys.P256.Blob.ToArray() };

        await Assert.ThrowsAsync<ProtocolException>(() => ConnectAsync(host));

        Assert.Empty(_questions.Asked);
        Assert.Equal(known, File.Exists(KnownHosts));
    }

    /// <summary>Nothing learned while the offer is made is trusted later: the file is read again.</summary>
    [Theory]
    [InlineData("@revoked river KEY", SshFailure.HostKeyRevoked)]
    [InlineData("river OTHER", SshFailure.HostKeyChanged)]
    public async Task The_file_is_read_again_for_the_verified_key(string line, SshFailure failure)
    {
        using var host = new ScriptedHost();
        var own = PublicKey.Parse(host.OwnKey, PublicKey.LeastRsaBits);
        await File.WriteAllTextAsync(KnownHosts, $"river {own.Line}\n", CancellationToken.None);

        var e = await Assert.ThrowsAsync<SshException>(() =>
            ConnectAsync(host, afterOffer: () =>
                File.WriteAllText(
                    KnownHosts,
                    line.Replace("KEY", own.Line, StringComparison.Ordinal)
                        .Replace("OTHER", MockKeys.P256.Line, StringComparison.Ordinal)
                )
            )
        );

        Assert.Equal(failure, e.Failure);
        Assert.Empty(_questions.Asked);
    }

    /// <summary>A host with several keys shows the known one, although we like another more.</summary>
    [Fact]
    public async Task The_host_is_asked_for_the_type_it_is_known_by()
    {
        await File.WriteAllTextAsync(
            KnownHosts,
            $"river {MockKeys.P521.Line}\n",
            CancellationToken.None
        );
        using var host = new ScriptedHost();

        await Assert.ThrowsAsync<SshException>(() => ConnectAsync(host));

        Assert.Equal("ecdsa-sha2-nistp521", host.ClientInit.HostKeys[0]);
        Assert.StartsWith(
            "trust other ",
            Assert.Single(_questions.Asked),
            StringComparison.Ordinal
        );
    }

    /// <summary>Connects up to the accepted login service.</summary>
    private async Task ConnectAsync(ScriptedHost host, Action? afterOffer = null)
    {
        var target = new SshTarget("river", "someone") { KnownHosts = [KnownHosts] };
        var decision = new HostKeyDecision(
            target,
            _questions,
            new TestLog(),
            OsTraits.Current,
            TimeProvider.System
        );
        var offers = await decision.OfferAsync(CancellationToken.None).Bounded();
        afterOffer?.Invoke();
        await using var attempt = new Attempt(host.Near, offers) { Decide = decision.DecideAsync };
        var playing = host.PlayAsync();
        try
        {
            await attempt.ExchangeAsync().Bounded();
            await attempt.RequestServiceAsync().Bounded();
            await playing.Bounded();
        }
        catch
        {
            await attempt.DisposeAsync();
            // The host sees the end of the connection.
            await Record.ExceptionAsync(() => playing.Bounded());
            throw;
        }
    }
}
