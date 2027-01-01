using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>Runs one connection for each algorithm we offer, up to the accepted login service.</summary>
internal static class Interop
{
    /// <summary>The offers with a single algorithm of one kind; the MACs need a cipher without a tag.</summary>
    internal static IEnumerable<(string Name, Offers Offers)> Each(bool hostKeys = true)
    {
        var all = new Offers();
        return
        [
            .. all.KeyExchanges.Select(name => (name, all with { KeyExchanges = [name] })),
            .. all
                .HostKeys.Where(_ => hostKeys)
                .Select(name => (name, all with { HostKeys = [name] })),
            .. all.Ciphers.Select(name => (name, all with { Ciphers = [name] })),
            .. all.Macs.Select(name =>
                (name, all with { Macs = [name], Ciphers = ["aes256-ctr"] })
            ),
        ];
    }

    /// <summary>
    /// The offers with a single weak algorithm of one kind, and everything else good: a host that is not
    /// strict can have them all.
    /// </summary>
    internal static IEnumerable<(string Name, Offers Offers)> EachWeak(bool hostKeys = true)
    {
        var good = new Offers();
        var all = Offers.Create(allowWeak: true);
        return
        [
            .. all
                .KeyExchanges.Except(good.KeyExchanges)
                .Select(name => (name, all with { KeyExchanges = [name] })),
            .. all
                .HostKeys.Except(good.HostKeys)
                .Where(_ => hostKeys)
                .Select(name => (name, all with { HostKeys = [name] })),
            .. all
                .Ciphers.Except(good.Ciphers)
                .Select(name =>
                    (name, all with { Ciphers = [name], Macs = ["hmac-sha2-256", "hmac-sha2-512"] })
                ),
            .. all
                .Macs.Except(good.Macs)
                .Select(name => (name, all with { Macs = [name], Ciphers = ["aes256-ctr"] })),
        ];
    }

    /// <summary>Connects and returns the result, once the host has accepted the login service.</summary>
    internal static async Task<ExchangeResult> ConnectAsync(int port, Offers offers)
    {
        var dialed = await new Dialer(new TestLog(), TimeProvider.System)
            .DialAsync("127.0.0.1", port, TestSettings.Bound, CancellationToken.None)
            .Bounded();
        await using var attempt = new Attempt(dialed.Stream, offers);
        var result = await attempt.ExchangeAsync().Bounded();
        Assert.Equal("ssh-userauth", await attempt.RequestServiceAsync().Bounded());
        return result;
    }

    /// <summary>
    /// Connects with each offer. Every failure but one for a name the host does not have fails the
    /// test.
    /// </summary>
    /// <returns>The names the host does not have.</returns>
    internal static async Task<List<string>> TryAsync(
        int port,
        IEnumerable<(string Name, Offers Offers)> offers
    )
    {
        var missing = new List<string>();
        foreach (var (name, offer) in offers)
        {
            try
            {
                var used = (await ConnectAsync(port, offer)).Algorithms;
                string?[] names =
                [
                    used.KeyExchange,
                    used.HostKey,
                    used.CipherToHost,
                    used.CipherToClient,
                    used.MacToHost,
                    used.MacToClient,
                ];
                Assert.Contains(name, names);
            }
            catch (SshException e) when (e.Failure == SshFailure.NoCommonAlgorithm)
            {
                missing.Add(name);
            }
            catch (Exception e)
            {
                Assert.Fail($"{name}: {e}");
            }
        }
        return missing;
    }
}
