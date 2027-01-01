namespace QPortico.Terminal.Engine;

/// <summary>
/// What DECSC saves. The default value is what DECRC restores when nothing was saved.
/// </summary>
/// <param name="Line">The cursor's row, from the top of the screen in every mode.</param>
/// <param name="Column">The cursor's column.</param>
/// <param name="PendingWrap">As <see cref="Screen.PendingWrap"/>.</param>
/// <param name="Style">The style; its link is not restored.</param>
/// <param name="Charsets">The character sets.</param>
/// <param name="Origin">As <see cref="Screen.Origin"/>.</param>
/// <param name="IsSet">False when nothing was saved.</param>
internal readonly record struct SavedState(
    int Line,
    int Column,
    bool PendingWrap,
    CellStyle Style,
    Charsets Charsets,
    bool Origin,
    bool IsSet
);
