namespace QPortico.App.Config;

/// <summary>Hashes in a line of the settings: hexadecimal digits, with commas between them, the newest last.</summary>
internal static class HashText
{
    /// <summary>Whether a text from outside has this form.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The digits of a hash.</param>
    /// <param name="most">The most hashes.</param>
    internal static bool IsValid(string text, int length, int most) =>
        text.Length == 0
        || (
            text.Length <= most * (length + 1)
            && text.Split(',')
                .All(each => each.Length == length && each.All(char.IsAsciiHexDigitUpper))
        );

    internal static bool Contains(string? text, string hash) => All(text).Contains(hash);

    /// <summary>Adds one, and drops the oldest over the limit.</summary>
    internal static string With(string? text, string hash, int most) =>
        string.Join(',', All(text).Where(each => each != hash).Append(hash).TakeLast(most));

    private static string[] All(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
}
