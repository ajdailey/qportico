namespace QPortico.Terminal.Engine;

/// <summary>A place in the text.</summary>
/// <param name="Row">The row.</param>
/// <param name="Column">
/// The column. The number of columns stands for the place after a full row, where the cursor waits
/// with a pending wrap.
/// </param>
internal readonly record struct TextPosition(long Row, int Column)
{
    public static bool operator <(TextPosition left, TextPosition right) =>
        left.Row < right.Row || left.Row == right.Row && left.Column < right.Column;

    public static bool operator >(TextPosition left, TextPosition right) => right < left;
}
