namespace QPortico.Terminal.Engine;

/// <summary>
/// The parts of pictures in a stored row: the number of runs, then three words for each. A run is a row
/// of cells that show consecutive cells of one picture.
/// <list type="number">
/// <item>The first column, and the number of cells in the high half.</item>
/// <item>The number of the picture.</item>
/// <item>The column in the picture, and the row in the high half.</item>
/// </list>
/// </summary>
internal static class PictureRuns
{
    /// <summary>The words of a run.</summary>
    internal const int RunWords = 3;

    private const int High = 16;

    /// <summary>The words that parts need.</summary>
    /// <param name="parts">The part in each cell of the row.</param>
    internal static int Words(ReadOnlySpan<PicturePart> parts)
    {
        var words = 1;
        while (!parts.IsEmpty)
        {
            words += parts[0].Picture == 0 ? 0 : RunWords;
            parts = parts[RunLength(parts)..];
        }
        return words;
    }

    /// <summary>Stores parts.</summary>
    /// <param name="parts">The part in each cell of the row.</param>
    /// <param name="packed">Receives as many as <see cref="Words"/> gives.</param>
    internal static void Pack(ReadOnlySpan<PicturePart> parts, Span<uint> packed)
    {
        var at = 1;
        for (var from = 0; from < parts.Length; )
        {
            var first = parts[from];
            var length = RunLength(parts[from..]);
            if (first.Picture != 0)
            {
                packed[at++] = (uint)(from | length << High);
                packed[at++] = first.Picture;
                packed[at++] = (uint)(first.Column | first.Row << High);
            }
            from += length;
        }
        packed[0] = (uint)(at / RunWords);
    }

    /// <summary>Restores parts.</summary>
    /// <param name="packed">The stored parts; words after them do no harm.</param>
    /// <param name="pictures">Receives them; it must be empty.</param>
    internal static void Unpack(ReadOnlySpan<uint> packed, RowPictures pictures)
    {
        Span<PicturePart> parts = stackalloc PicturePart[pictures.Parts.Length];
        parts.Clear();
        for (var run = 0; run < packed[0]; run++)
        {
            var (place, picture, from) = Run(packed, run);
            var cells = parts.Slice((ushort)place, (int)(place >> High));
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = new PicturePart(picture, (ushort)(from + i), (ushort)(from >> High));
            }
        }
        pictures.Put(0, parts);
    }

    /// <summary>The number of the picture of a run.</summary>
    /// <param name="packed">The stored parts.</param>
    /// <param name="run">The run.</param>
    internal static uint Picture(ReadOnlySpan<uint> packed, int run) => Run(packed, run).Picture;

    /// <summary>The number of cells at the start that belong to one run, or 1 without a part.</summary>
    /// <param name="parts">The parts, at least one.</param>
    internal static int RunLength(ReadOnlySpan<PicturePart> parts)
    {
        var (first, length) = (parts[0], 1);
        while (
            first.Picture != 0
            && length < parts.Length
            && parts[length] == first with { Column = (ushort)(first.Column + length) }
        )
        {
            length++;
        }
        return length;
    }

    private static (uint Place, uint Picture, uint From) Run(ReadOnlySpan<uint> packed, int run)
    {
        var words = packed.Slice(1 + RunWords * run, RunWords);
        return (words[0], words[1], words[2]);
    }
}
