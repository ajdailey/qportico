using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>What the system's <c>sshd</c> needs in its configuration to accept weak algorithms.</summary>
internal static class WeakServer
{
    /// <summary>Finds the weak algorithms it has.</summary>
    /// <param name="keyExchanges">Others to add, because only the first line of a kind counts.</param>
    /// <returns>The lines that add them, and the names it does not know.</returns>
    internal static async Task<(string[] Options, List<string> Unknown)> FindOptionsAsync(
        params string[] keyExchanges
    )
    {
        var good = new Offers();
        var all = Offers.Create(allowWeak: true);
        (string Option, IEnumerable<string> Names)[] lists =
        [
            ("KexAlgorithms", all.KeyExchanges.Except(good.KeyExchanges)),
            ("HostKeyAlgorithms", all.HostKeys.Except(good.HostKeys)),
            ("Ciphers", all.Ciphers.Except(good.Ciphers)),
            ("MACs", all.Macs.Except(good.Macs)),
        ];
        var options = new List<string>();
        var unknown = new List<string>();
        foreach (var (option, names) in lists)
        {
            List<string> known = option == "KexAlgorithms" ? [.. keyExchanges] : [];
            foreach (var name in names)
            {
                var knows = await OpenSshHost.KnowsAsync($"{option} +{name}");
                (knows ? known : unknown).Add(name);
            }
            if (known.Count > 0)
            {
                options.Add($"{option} +{string.Join(',', known)}");
            }
        }
        return ([.. options], unknown);
    }

    /// <summary>
    /// Settings that only newer servers know: some systems refuse short RSA keys, and OpenSSH 9.8 and
    /// later turn a client away that ends without a login, as each connection here does.
    /// </summary>
    internal static async Task<string[]> FindSettingsAsync()
    {
        var settings = new List<string>();
        foreach (var setting in new[] { "RequiredRSASize 1024", "PerSourcePenalties no" })
        {
            if (await OpenSshHost.KnowsAsync(setting))
            {
                settings.Add(setting);
            }
        }
        return [.. settings];
    }
}
