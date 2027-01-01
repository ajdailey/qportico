using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>What the configuration files can ask about this computer.</summary>
public static class LocalComputer
{
    /// <summary>Asks the system for the addresses of every network that is up. It sends nothing.</summary>
    /// <exception cref="NetworkInformationException">The system does not say.</exception>
    public static IReadOnlyList<IPAddress> Addresses() =>
        [
            .. NetworkInterface
                .GetAllNetworkInterfaces()
                .Where(each =>
                    each.OperationalStatus == OperationalStatus.Up
                    && each.NetworkInterfaceType != NetworkInterfaceType.Loopback
                )
                .SelectMany(each => each.GetIPProperties().UnicastAddresses)
                .Select(each => each.Address),
        ];

    /// <summary>Copies the environment. It can hold secrets: never log it.</summary>
    /// <param name="os">Tells how its names compare.</param>
    public static IReadOnlyDictionary<string, string> Environment(OsTraits os)
    {
        var variables = new Dictionary<string, string>(os.VariableNames);
        foreach (DictionaryEntry each in System.Environment.GetEnvironmentVariables())
        {
            variables[(string)each.Key] = (string?)each.Value ?? "";
        }
        return variables;
    }
}
