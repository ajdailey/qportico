namespace QPortico.Core.Terminal;

/// <summary>Tells the script of what a key types.</summary>
public static class KeyScript
{
    /// <summary>
    /// Reports whether a key belongs to a layout of another script than Latin, such as Cyrillic, Greek or Arabic. With
    /// Ctrl such a key stands for the US key in its place. Signs and Latin letters with an accent do not count: they can
    /// be in the place of any US letter.
    /// </summary>
    /// <param name="text">What the key types without Ctrl and Alt.</param>
    public static bool IsOther(string? text) =>
        // From Greek on, without what lies between the scripts: Latin letters, signs, and the system's own characters.
        text
            is [
                (>= '\u0370' and < '\u1d00')
                or (>= '\u2c80' and < '\ua720')
                or (>= '\ua800' and < '\ue000')
                or (>= '\uf900' and < '\uff00'),
                ..,
            ];
}
