namespace QPortico.App.Config;

/// <summary>The hashes of notes the user has seen, see <see cref="HashText"/>.</summary>
/// <param name="Text">The saved text; <see cref="Parse"/> checks one from outside.</param>
public readonly record struct SeenHashes(string? Text)
{
    /// <summary>The digits kept of a hash. Two notes with the same ones only hide a note.</summary>
    internal const int Length = 16;

    /// <summary>The most hashes; the oldest go first.</summary>
    internal const int Most = 100;

    /// <summary>Reads the saved text; null when it is damaged.</summary>
    internal static SeenHashes? Parse(string text) =>
        text.Length == 0 ? default(SeenHashes)
        : HashText.IsValid(text, Length, Most) ? new(text)
        : null;

    internal bool Contains(string hash) => HashText.Contains(Text, Short(hash));

    /// <summary>Adds one.</summary>
    internal SeenHashes With(string hash) =>
        Contains(hash) ? this : new(HashText.With(Text, Short(hash), Most));

    /// <summary>Returns the saved text.</summary>
    public override string ToString() => Text ?? "";

    private static string Short(string hash) => hash[..Math.Min(hash.Length, Length)];
}
