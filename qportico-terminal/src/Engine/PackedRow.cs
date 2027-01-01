using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The form of a row in the scrollback, in words of 32 bits:
/// <list type="number">
/// <item>The number of stored cells in bits 0 to 9, and the flags below.</item>
/// <item>Unless the row is <see cref="Simple"/>: the number of styles, then the
/// words of the marks in bits 0 to 15 and of the links above them.</item>
/// <item>With <see cref="Filled"/>: the style of the cells that are not stored.</item>
/// <item>Per run of equal style the four words of <see cref="CellStyle"/> and the cell after its
/// last one.</item>
/// <item>The cells: a byte each with <see cref="Bytes"/>, 0 for a blank one, else a word.</item>
/// <item>The two areas of <see cref="RowText"/>.</item>
/// <item>With <see cref="Pictures"/>: the area of <see cref="PictureRuns"/>.</item>
/// </list>
/// </summary>
internal static class PackedRow
{
    /// <summary>As <see cref="Row.Wrapped"/>.</summary>
    internal const uint Wrapped = 1 << 10;

    /// <summary>As <see cref="Row.HasGap"/>.</summary>
    internal const uint Gap = 1 << 11;

    /// <summary>As <see cref="Row.IsPrompt"/>.</summary>
    internal const uint Prompt = 1 << 12;

    /// <summary>All cells are blank or hold one of the first 256 characters.</summary>
    internal const uint Bytes = 1 << 13;

    /// <summary>The cells that are not stored have a style.</summary>
    internal const uint Filled = 1 << 14;

    /// <summary>Only the first word stands before the cells, which are <see cref="Bytes"/>.</summary>
    internal const uint Simple = 1 << 15;

    /// <summary>Cells show a picture.</summary>
    internal const uint Pictures = 1 << 16;

    /// <summary>The words before the styles, unless the row is <see cref="Simple"/>.</summary>
    internal const int HeadWords = 3;

    /// <summary>The words of a style.</summary>
    internal const int StyleWords = 5;

    /// <summary>Where the size of the links starts in the third word.</summary>
    internal const int LinkShift = 16;

    /// <summary>
    /// The most words of a row: 1,000 cells, each with a style, all marks and links, and
    /// 1,000 parts of pictures.
    /// </summary>
    internal const int Most =
        HeadWords
        + 1001 * StyleWords
        + 1000
        + RowText.MostMarks
        + RowText.MostLinkBytes / sizeof(uint)
        + 1
        + 1000 * PictureRuns.RunWords;

    private const uint Length = (1 << 10) - 1;
    private const uint Marks = 0xFFFF;
    private const uint NotByte = ~0xFFu;

    /// <summary>The words that hold a byte per cell.</summary>
    /// <param name="cells">The number of cells.</param>
    internal static int WordsForBytes(int cells) => (cells + sizeof(uint) - 1) / sizeof(uint);

    /// <summary>The least rows a stored row takes in another width.</summary>
    /// <param name="packed">The stored row.</param>
    /// <param name="columns">The other width.</param>
    internal static int LeastRows(ReadOnlySpan<uint> packed, int columns)
    {
        var cells = (int)(packed[0] & Length);
        return (packed[0] & Wrapped) != 0
            ? cells / columns
            : Math.Max(1, (cells + columns - 1) / columns);
    }

    /// <summary>
    /// The words of a row's links. Each row that a part of it goes to can need all of them.
    /// </summary>
    /// <param name="packed">The packed row.</param>
    internal static int LinkWords(ReadOnlySpan<uint> packed) =>
        (packed[0] & Simple) != 0 ? 0 : (int)(packed[2] >> LinkShift);

    /// <summary>The pictures of a row, as <see cref="PictureRuns"/> describes; empty for none.</summary>
    /// <param name="packed">The packed row.</param>
    internal static ReadOnlySpan<uint> PictureArea(ReadOnlySpan<uint> packed)
    {
        var head = packed[0];
        if ((head & Pictures) == 0)
        {
            return [];
        }
        var length = (int)(head & Length);
        return packed[
            (
                HeadWords
                + ((int)packed[1] + ((head & Filled) != 0 ? 1 : 0)) * StyleWords
                + ((head & Bytes) != 0 ? WordsForBytes(length) : length)
                + (int)(packed[2] & Marks)
                + (int)(packed[2] >> LinkShift)
            )..
        ];
    }

    /// <summary>Restores a row.</summary>
    /// <param name="packed">The packed row; words after it do no harm.</param>
    /// <param name="row">Receives the cells; as wide as the row was.</param>
    /// <param name="text">Receives the text the cells refer to.</param>
    /// <param name="pictures">The pictures; null when the row keeps none alive.</param>
    internal static void Unpack(
        ReadOnlySpan<uint> packed,
        Row row,
        RowText text,
        PictureStore? pictures = null
    )
    {
        var pictureArea = PictureArea(packed);
        var head = packed[0];
        var length = (int)(head & Length);
        var isSimple = (head & Simple) != 0;
        var (runs, areas) = isSimple ? (0, 0u) : ((int)packed[1], packed[2]);
        packed = packed[(isSimple ? 1 : HeadWords)..];
        var fill = default(CellStyle);
        if ((head & Filled) != 0)
        {
            fill = CellStyle.Load(packed);
            packed = packed[StyleWords..];
        }
        row.Prepare(length, runs > 0, fill);
        row.Wrapped = (head & Wrapped) != 0;
        row.HasGap = (head & Gap) != 0;
        row.IsPrompt = (head & Prompt) != 0;
        var styles = row.Style;
        for (var from = 0; runs > 0; runs--)
        {
            var end = (int)packed[StyleWords - 1];
            styles[from..end].Fill(CellStyle.Load(packed));
            from = end;
            packed = packed[StyleWords..];
        }
        if ((head & Bytes) != 0)
        {
            UnpackBytes(MemoryMarshal.AsBytes(packed)[..length], row.Text);
            packed = packed[WordsForBytes(length)..];
        }
        else
        {
            packed[..length].CopyTo(row.Text);
            packed = packed[length..];
        }
        var (marks, links) = ((int)(areas & Marks), (int)(areas >> LinkShift));
        text.Load(packed[..marks], packed.Slice(marks, links));
        if (!pictureArea.IsEmpty)
        {
            row.LoadPictures(pictureArea, pictures);
        }
    }

    /// <summary>The number of cells at the start that have the style of the first one.</summary>
    /// <param name="styles">The styles, at least one.</param>
    internal static int RunLength(ReadOnlySpan<CellStyle> styles)
    {
        var values = MemoryMarshal.Cast<CellStyle, Vector128<uint>>(styles);
        var (first, count) = (values[0], 1);
        while (count < values.Length && values[count] == first)
        {
            count++;
        }
        return count;
    }

    /// <summary>Stores a byte per cell, if all cells allow it.</summary>
    /// <param name="cells">The cells.</param>
    /// <param name="packed">Receives the bytes. On failure its content is undefined.</param>
    /// <returns>False when a cell holds another character.</returns>
    internal static bool TryPackBytes(ReadOnlySpan<uint> cells, Span<uint> packed)
    {
        var words = WordsForBytes(cells.Length);
        if (words == 0)
        {
            return true;
        }
        // The bytes after the last cell would otherwise hold old text.
        packed[words - 1] = 0;
        var bytes = MemoryMarshal.AsBytes(packed[..words]);
        var at = 0;
        for (; at + Vector128<byte>.Count <= cells.Length; at += Vector128<byte>.Count)
        {
            var part = cells.Slice(at, Vector128<byte>.Count);
            var first = Vector128.Create(part);
            var second = Vector128.Create(part[4..]);
            var third = Vector128.Create(part[8..]);
            var fourth = Vector128.Create(part[12..]);
            if ((Excess(first) | Excess(second) | Excess(third) | Excess(fourth)) != default)
            {
                return false;
            }
            Vector128
                .Narrow(Vector128.Narrow(first, second), Vector128.Narrow(third, fourth))
                .CopyTo(bytes[at..]);
        }
        for (; at < cells.Length; at++)
        {
            var cell = cells[at];
            if (cell != CellText.Blank && (cell & NotByte) != CellText.NarrowText)
            {
                return false;
            }
            bytes[at] = (byte)cell;
        }
        return true;
    }

    /// <summary>What makes cells unfit for a byte: 0 for each fit one.</summary>
    private static Vector128<uint> Excess(Vector128<uint> cells)
    {
        var flags = Vector128.Create(CellText.NarrowText);
        var blank = Vector128.Equals(cells, default);
        return (cells & Vector128.Create(NotByte)) ^ Vector128.AndNot(flags, blank);
    }

    private static void UnpackBytes(ReadOnlySpan<byte> bytes, Span<uint> cells)
    {
        var at = 0;
        for (; at + Vector128<byte>.Count <= bytes.Length; at += Vector128<byte>.Count)
        {
            var (low, high) = Vector128.Widen(Vector128.Create(bytes[at..]));
            var target = cells.Slice(at, Vector128<byte>.Count);
            var (first, second) = Vector128.Widen(low);
            var (third, fourth) = Vector128.Widen(high);
            Flagged(first).CopyTo(target);
            Flagged(second).CopyTo(target[4..]);
            Flagged(third).CopyTo(target[8..]);
            Flagged(fourth).CopyTo(target[12..]);
        }
        for (; at < bytes.Length; at++)
        {
            cells[at] = bytes[at] == 0 ? CellText.Blank : bytes[at] | CellText.NarrowText;
        }
    }

    private static Vector128<uint> Flagged(Vector128<uint> cells) =>
        cells
        | Vector128.AndNot(Vector128.Create(CellText.NarrowText), Vector128.Equals(cells, default));
}
