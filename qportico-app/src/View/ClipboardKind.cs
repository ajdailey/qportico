namespace QPortico.App.View;

/// <summary>Where copied text goes and pasted text comes from.</summary>
public enum ClipboardKind
{
    /// <summary>The clipboard, for the Copy and Paste commands.</summary>
    Clipboard,

    /// <summary>
    /// The primary selection: the text selected last in any program. Only where
    /// <see cref="Core.Util.Os.OsTraits.HasPrimarySelection"/> is true.
    /// </summary>
    Primary,
}
