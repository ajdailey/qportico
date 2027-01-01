namespace QPortico.Terminal.Engine;

/// <summary>
/// What selects the function of a sequence. A part that is absent is U+0000. Match all four parts,
/// with a positional pattern: <c>CSI m</c>, <c>CSI > m</c> and <c>CSI ? m</c> differ only in the
/// marker.
/// </summary>
/// <param name="Marker">The private marker, <c>&lt;</c>, <c>=</c>, <c>&gt;</c> or <c>?</c>.</param>
/// <param name="First">The first intermediate, U+0020 to U+002F.</param>
/// <param name="Second">The second intermediate.</param>
/// <param name="Final">The final character.</param>
internal readonly record struct SequenceName(char Marker, char First, char Second, char Final);
