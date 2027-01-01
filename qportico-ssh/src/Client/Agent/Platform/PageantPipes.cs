using System.Buffers;

namespace QPortico.Ssh.Client.Agent.Platform;

/// <summary>
/// Finds the pipes of Pageant, PuTTY's agent. Its name ends with 64 hexadecimal digits that differ from start
/// to start, so it is looked up in the system's list. Any account can add a fitting name:
/// <see cref="WindowsAgent"/> checks the owner.
/// </summary>
internal static class PageantPipes
{
    /// <summary>The most pipes that are tried. A user has one.</summary>
    internal const int Most = 8;

    private const int _digits = 64;

    private const string _folder = @"\\.\pipe\";

    private static readonly SearchValues<char> _hexadecimal = SearchValues.Create(
        "0123456789abcdefABCDEF"
    );

    /// <summary>Lists the names after <c>\\.\pipe\</c> of all pipes of this computer.</summary>
    /// <exception cref="IOException">The system does not list them.</exception>
    internal static IEnumerable<string> List() =>
        Directory.EnumerateFiles(_folder).Select(path => path[_folder.Length..]);

    /// <summary>Returns those that Pageant can have made for a user.</summary>
    /// <param name="names">The names of all pipes.</param>
    /// <param name="user">The user's name on this computer.</param>
    internal static IReadOnlyList<string> Of(IEnumerable<string> names, string user)
    {
        var start = $"pageant.{user}.";
        return
        [
            .. names
                .Where(name =>
                    name.Length == start.Length + _digits
                    && name.StartsWith(start, StringComparison.OrdinalIgnoreCase)
                    && name.AsSpan(start.Length).IndexOfAnyExcept(_hexadecimal) < 0
                )
                .Take(Most),
        ];
    }
}
