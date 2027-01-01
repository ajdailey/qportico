using System.Globalization;
using System.Net;

namespace QPortico.Core.Ssh.Config;

/// <summary>Reads the numbers of a configuration file.</summary>
internal static class ConfigNumbers
{
    /// <summary>The longest time that is told from a longer one: 365 days.</summary>
    internal const long LongestSeconds = 365L * 24 * 60 * 60;

    /// <summary>Reads a port; null for another text. Names of services are not looked up.</summary>
    /// <param name="text">The text.</param>
    /// <param name="least">The least number.</param>
    internal static int? Port(string text, int least = 1) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
        && port >= least
        && port <= IPEndPoint.MaxPort
            ? port
            : null;

    /// <summary>
    /// Reads a time as sshd_config(5) describes it, such as <c>90</c>, <c>90s</c> or <c>1h30m</c>; null for
    /// another text. A longer time than <see cref="LongestSeconds"/> becomes that.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static TimeSpan? Time(string text)
    {
        long all = 0;
        long number = -1;
        foreach (var letter in text)
        {
            if (char.IsAsciiDigit(letter))
            {
                number = Math.Min((Math.Max(number, 0) * 10) + (letter - '0'), LongestSeconds);
                continue;
            }
            long unit = char.ToLowerInvariant(letter) switch
            {
                's' => 1,
                'm' => 60,
                'h' => 60 * 60,
                'd' => 24 * 60 * 60,
                'w' => 7 * 24 * 60 * 60,
                _ => 0,
            };
            if (unit == 0 || number < 0)
            {
                return null;
            }
            all = Math.Min(all + (number * unit), LongestSeconds);
            number = -1;
        }
        return text.Length == 0
            ? null
            : TimeSpan.FromSeconds(Math.Min(all + Math.Max(number, 0), LongestSeconds));
    }
}
