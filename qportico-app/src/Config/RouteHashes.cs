using System.Security.Cryptography;

namespace QPortico.App.Config;

/// <summary>
/// The lines of the SSH configuration without which the user connects anyway, each as the whole hash of a
/// <c>RouteDoubt</c>. See <see cref="HashText"/>.
/// </summary>
/// <param name="Text">The saved text; <see cref="Parse"/> checks one from outside.</param>
public readonly record struct RouteHashes(string? Text)
{
    /// <summary>The most answers; the oldest go first.</summary>
    internal const int Most = 100;

    /// <summary>Reads the saved text; null when it is damaged.</summary>
    internal static RouteHashes? Parse(string text) =>
        text.Length == 0 ? default(RouteHashes)
        : HashText.IsValid(text, 2 * SHA256.HashSizeInBytes, Most) ? new(text)
        : null;

    internal bool Contains(string hash) => HashText.Contains(Text, hash);

    /// <summary>Adds an answer.</summary>
    internal RouteHashes With(string hash) => new(HashText.With(Text, hash, Most));

    /// <summary>Returns the saved text.</summary>
    public override string ToString() => Text ?? "";
}
