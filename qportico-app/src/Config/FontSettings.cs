namespace QPortico.App.Config;

/// <summary>The terminal's font, with sizes in points.</summary>
/// <param name="Family"><c>font.family</c>: the family; null for the platform's.</param>
/// <param name="Size"><c>font.size</c>: the set size; 0 for the platform's.</param>
/// <param name="Zoom"><c>font.zoom</c>: the size zooming chose; 0 when not zoomed.</param>
public readonly record struct FontSettings(string? Family = null, int Size = 0, int Zoom = 0)
{
    /// <summary>The smallest size.</summary>
    public const int Smallest = 4;

    /// <summary>The largest size.</summary>
    public const int Largest = 72;

    /// <summary>The longest family name.</summary>
    public const int FamilyLength = 128;

    /// <summary>Tells whether a text can be the name of a family.</summary>
    /// <param name="family">The text.</param>
    public static bool IsFamily(string family) =>
        family.Length is > 0 and <= FamilyLength
        // The toolkit reads a font from the address before a #.
        && !family.Contains('#')
        // A line end would add a setting to the file.
        && !family.Any(char.IsControl);

    /// <summary>Returns the size to draw with: the zoomed, else the set, else the platform's.</summary>
    /// <param name="platform">The platform's size.</param>
    public int Effective(int platform) =>
        Zoom != 0 ? Zoom
        : Size != 0 ? Size
        : platform;

    /// <summary>Returns the font some steps of one point larger, within the limits.</summary>
    /// <param name="steps">The steps; negative for smaller.</param>
    /// <param name="platform">The platform's size.</param>
    public FontSettings Zoomed(int steps, int platform) =>
        this with
        {
            Zoom = Math.Clamp(Effective(platform) + steps, Smallest, Largest),
        };
}
