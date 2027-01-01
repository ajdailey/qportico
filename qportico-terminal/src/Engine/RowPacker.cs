namespace QPortico.Terminal.Engine;

/// <summary>
/// Turns a row into a few words, as <see cref="PackedRow"/> describes, and back.
/// </summary>
internal sealed class RowPacker
{
    private readonly RowText _text = new();
    private readonly LinkMap _links = new();
    private uint[] _packed = new uint[256];

    /// <summary>
    /// The work of the last row for <see cref="WorkBudget"/>: the cells read, the words written, the
    /// links looked for, and a part that is the same for each row.
    /// </summary>
    internal int Work { get; private set; }

    /// <summary>Packs a row. Its cells do not change, but it can store fewer of them.</summary>
    /// <param name="row">The row.</param>
    /// <param name="text">The text its cells refer to.</param>
    /// <param name="isPlain">True to leave out marks and links, which take the most time.</param>
    /// <returns>The packed row, valid until the next call.</returns>
    internal ReadOnlySpan<uint> Pack(Row row, IRowText text, bool isPlain = false)
    {
        // Reading blank cells at the end counts too, though they are not stored.
        var read = row.Pictures == null ? row.Used : row.Columns;
        row.Compact();
        read = Math.Max(read, row.Used);
        var cells = row.Text;
        var head =
            (uint)cells.Length
            | (row.Wrapped ? PackedRow.Wrapped : 0)
            | (row.Wrapped && row.HasGap ? PackedRow.Gap : 0)
            | (row.IsPrompt ? PackedRow.Prompt : 0);
        if (!row.IsStyled && row.FillStyle.IsDefault && row.Pictures == null)
        {
            // The usual row: a word and a byte per cell.
            var words = 1 + PackedRow.WordsForBytes(cells.Length);
            var simple = Room(words);
            if (PackedRow.TryPackBytes(cells, simple[1..]))
            {
                simple[0] = head | PackedRow.Bytes | PackedRow.Simple;
                Work = WorkBudget.SlowRow + read + words;
                return simple;
            }
        }
        _text.Clear();
        if (isPlain)
        {
            _text.Close();
        }
        var packed = PackAny(row, text, head);
        Work = WorkBudget.SlowRow + read + packed.Length + _links.Lookups * WorkBudget.StoredLink;
        return packed;
    }

    private ReadOnlySpan<uint> PackAny(Row row, IRowText text, uint head)
    {
        var cells = row.Text;
        _links.Clear();
        const int StyleStart = PackedRow.HeadWords;
        var most = StyleStart + PackedRow.StyleWords * (row.Style.Length + 1) + cells.Length;
        var packed = Room(most);
        var at = StyleStart;
        if (!row.FillStyle.IsDefault)
        {
            head |= PackedRow.Filled;
            Put(row.FillStyle, 0, packed[at..]);
            at += PackedRow.StyleWords;
        }
        var runs = 0;
        var styles = row.Style;
        for (var from = 0; from < styles.Length; runs++)
        {
            var style = styles[from];
            from += PackedRow.RunLength(styles[from..]);
            Put(style with { Link = _links.Number(style.Link, text, _text) }, from, packed[at..]);
            at += PackedRow.StyleWords;
        }
        if (PackedRow.TryPackBytes(cells, packed[at..]))
        {
            head |= PackedRow.Bytes;
            at += PackedRow.WordsForBytes(cells.Length);
        }
        else
        {
            var target = packed.Slice(at, cells.Length);
            cells.CopyTo(target);
            foreach (ref var cell in target)
            {
                if ((cell & CellText.Cluster) != 0)
                {
                    cell = _text.AddMarks(cell, text);
                }
            }
            at += cells.Length;
        }
        var marks = _text.MarkArea;
        var links = _text.LinkArea;
        packed[0] = head;
        packed[1] = (uint)runs;
        packed[2] = (uint)(marks.Length | links.Length << PackedRow.LinkShift);
        packed = Room(at + marks.Length + links.Length);
        marks.CopyTo(packed[at..]);
        links.CopyTo(packed[(at + marks.Length)..]);
        if (row.Pictures is { } pictures)
        {
            at = packed.Length;
            packed = Room(at + PictureRuns.Words(pictures.Parts));
            packed[0] |= PackedRow.Pictures;
            PictureRuns.Pack(pictures.Parts, packed[at..]);
        }
        return packed;
    }

    private static void Put(CellStyle style, int end, Span<uint> packed)
    {
        packed[4] = (uint)end;
        style.Store(packed);
    }

    /// <summary>The start of the buffer, which keeps its content when it grows.</summary>
    private Span<uint> Room(int words)
    {
        if (words > _packed.Length)
        {
            Array.Resize(ref _packed, Math.Max(words, _packed.Length * 2));
        }
        return _packed.AsSpan(0, words);
    }
}
