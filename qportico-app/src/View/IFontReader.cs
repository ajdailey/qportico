namespace QPortico.App.View;

/// <summary>
/// Reads the installed fonts for a choice of them, on a worker. It leaves the toolkit's own store of fonts alone: a font
/// in there can become the one that draws a character another font lacks.
/// </summary>
public interface IFontReader
{
    /// <summary>Returns the names of the families, as the system has them. Untrusted text.</summary>
    IReadOnlyList<string> Names();

    /// <summary>Measures whether all letters of a font are equally wide. It can throw for a damaged file.</summary>
    /// <param name="family">One of the names.</param>
    bool IsFixedWidth(string family);
}
