using System.Security.Cryptography;
using System.Text;

namespace QPortico.App.Config;

/// <summary>
/// The <c>ProxyCommand</c> lines that may always start, each with the program it was allowed for, as whole SHA-256
/// hashes: a line can hold a password. See <see cref="HashText"/>.
/// </summary>
/// <param name="Text">The saved text; <see cref="Parse"/> checks one from outside.</param>
public readonly record struct CommandHashes(string? Text)
{
    /// <summary>The most lines; the oldest go first.</summary>
    internal const int Most = 100;

    /// <summary>Reads the saved text; null when it is damaged.</summary>
    internal static CommandHashes? Parse(string text) =>
        text.Length == 0 ? default(CommandHashes)
        : HashText.IsValid(text, 2 * SHA256.HashSizeInBytes, Most) ? new(text)
        : null;

    /// <param name="line">The line as written.</param>
    /// <param name="program">The full path of the program.</param>
    internal bool Contains(string line, string program) =>
        HashText.Contains(Text, Hash(line, program));

    /// <summary>Adds a line.</summary>
    /// <param name="line">The line as written.</param>
    /// <param name="program">The full path of the program.</param>
    internal CommandHashes With(string line, string program) =>
        new(HashText.With(Text, Hash(line, program), Most));

    /// <summary>Returns the saved text.</summary>
    public override string ToString() => Text ?? "";

    /// <summary>A line has no line break, so no other pair has the same text.</summary>
    private static string Hash(string line, string program) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{line}\n{program}")));
}
