using System.Runtime.Intrinsics;

namespace QPortico.Terminal.Engine;

/// <summary>
/// One row of a screen. Cells from <see cref="Used"/> on are not stored: they equal the fill, so
/// erasing a row costs the same for any width. Every operation keeps both halves of a wide
/// character together; one that is cut becomes two blanks.
/// </summary>
/// <param name="columns">The number of cells.</param>
internal sealed class Row(int columns)
{
    private readonly uint[] _text = new uint[columns];

    /// <summary>Valid below <see cref="Used"/> while <see cref="IsStyled"/>.</summary>
    private readonly CellStyle[] _style = new CellStyle[columns];

    private uint _fillText;
    private CellStyle _fillStyle;
    private RowPictures? _pictures;

    /// <summary>The number of cells.</summary>
    internal int Columns => _text.Length;

    /// <summary>The number of stored cells.</summary>
    internal int Used { get; private set; }

    /// <summary>False when all stored cells have the default style.</summary>
    internal bool IsStyled { get; private set; }

    /// <summary>True when the terminal continued the text in the next row.</summary>
    internal bool Wrapped { get; set; }

    /// <summary>
    /// True when the text went on in the next row one column early, because a wide character did not
    /// fit. The last cell is then blank and no part of the text.
    /// </summary>
    internal bool HasGap { get; set; }

    /// <summary>True when the program marked the row as the start of a prompt.</summary>
    internal bool IsPrompt { get; set; }

    /// <summary>
    /// The parts of pictures in the cells, or null. A cell with a part is blank and has no link.
    /// <see cref="Used"/> does not count it.
    /// </summary>
    internal RowPictures? Pictures => _pictures;

    /// <summary>The style of the cells that are not stored.</summary>
    internal CellStyle FillStyle => _fillStyle;

    /// <summary>
    /// The stored cells' content. Whoever changes it keeps both halves of a wide character together.
    /// </summary>
    internal Span<uint> Text => _text.AsSpan(0, Used);

    /// <summary>The stored cells' style; empty unless <see cref="IsStyled"/>.</summary>
    internal Span<CellStyle> Style => _style.AsSpan(0, IsStyled ? Used : 0);

    /// <summary>The content of a cell, as <see cref="CellText"/> describes.</summary>
    /// <param name="column">The cell.</param>
    internal uint TextAt(int column) => column < Used ? _text[column] : _fillText;

    /// <summary>The style of a cell.</summary>
    /// <param name="column">The cell.</param>
    internal CellStyle StyleAt(int column) =>
        column >= Used ? _fillStyle
        : IsStyled ? _style[column]
        : default;

    /// <summary>What a cell shows of a picture.</summary>
    /// <param name="column">The cell.</param>
    internal PicturePart PartAt(int column) => _pictures?.Parts[column] ?? default;

    /// <summary>Makes all cells equal.</summary>
    /// <param name="style">Their style.</param>
    /// <param name="text">Their content: not a half of a wide character and not a cluster.</param>
    internal void Fill(CellStyle style, uint text = CellText.Blank)
    {
        ClearPictures(0, Columns);
        Used = 0;
        IsStyled = Wrapped = HasGap = IsPrompt = false;
        _fillText = text;
        _fillStyle = style;
    }

    /// <summary>Stores no more cells than needed, all blank ones at the end left out.</summary>
    internal void Compact()
    {
        if (_fillText != CellText.Blank)
        {
            Extend(Columns);
        }
        Trim(Columns, CellText.Blank, _fillStyle);
    }

    /// <summary>
    /// Makes room for new content. The caller fills <see cref="Text"/> and <see cref="Style"/>.
    /// </summary>
    /// <param name="used">The number of stored cells.</param>
    /// <param name="styled">True when they have styles.</param>
    /// <param name="fill">The style of the other cells.</param>
    internal void Prepare(int used, bool styled, CellStyle fill)
    {
        Fill(fill);
        Used = used;
        IsStyled = styled;
    }

    /// <summary>
    /// Copies cells of another row behind the stored ones, which they must fit. Pictures are not
    /// copied, see <see cref="TakePictures"/>.
    /// </summary>
    /// <param name="source">The other row, of any width.</param>
    /// <param name="from">The first cell.</param>
    /// <param name="count">The number of cells.</param>
    internal void Append(Row source, int from, int count)
    {
        source.Extend(from + count);
        source._text.AsSpan(from, count).CopyTo(_text.AsSpan(Used));
        if (source.IsStyled)
        {
            UseStyles();
            source._style.AsSpan(from, count).CopyTo(_style.AsSpan(Used));
        }
        else if (IsStyled)
        {
            _style.AsSpan(Used, count).Clear();
        }
        Used += count;
    }

    /// <summary>Gives the cells that are not stored a style.</summary>
    /// <param name="style">The style.</param>
    internal void FillRest(CellStyle style) => _fillStyle = style;

    /// <summary>
    /// Shows a picture in cells, whose text and link are lost. They keep their background. The row does
    /// not go on in the next one when its last cell shows a picture.
    /// </summary>
    /// <param name="column">The first cell.</param>
    /// <param name="parts">The parts, none of them empty.</param>
    /// <param name="store">The pictures.</param>
    internal void Cover(int column, ReadOnlySpan<PicturePart> parts, PictureStore? store)
    {
        var end = column + parts.Length;
        Split(column, StyleAt(column).Erased);
        Split(end, StyleAt(end - 1).Erased);
        if (_fillText != CellText.Blank)
        {
            Extend(end);
        }
        var stored = Math.Min(end, Used);
        if (column < stored)
        {
            _text.AsSpan(column..stored).Clear();
            if (IsStyled)
            {
                foreach (ref var style in _style.AsSpan(column..stored))
                {
                    style = style.WithoutText;
                }
            }
        }
        if (end == Columns)
        {
            Wrapped = HasGap = false;
        }
        _pictures ??= new RowPictures(Columns, store);
        _pictures.Put(column, parts);
    }

    /// <summary>
    /// Copies the parts of pictures of another row into the same columns. The cells must be copied too.
    /// </summary>
    /// <param name="source">The other row, of any width.</param>
    /// <param name="store">The pictures; null when this row keeps none alive.</param>
    internal void TakePictures(Row source, PictureStore? store)
    {
        if (source._pictures is { } pictures)
        {
            _pictures = new RowPictures(Columns, store);
            _pictures.Put(0, pictures.Parts[..Math.Min(Columns, source.Columns)]);
            DropPictures();
        }
    }

    /// <summary>Restores the pictures of a stored row into a row that has none.</summary>
    /// <param name="packed">The runs, as <see cref="PictureRuns"/> describes.</param>
    /// <param name="store">The pictures; null when this row keeps none alive.</param>
    internal void LoadPictures(ReadOnlySpan<uint> packed, PictureStore? store)
    {
        _pictures = new RowPictures(Columns, store);
        PictureRuns.Unpack(packed, _pictures);
    }

    /// <summary>Writes ASCII characters.</summary>
    /// <param name="column">The first cell.</param>
    /// <param name="text">The characters, which must fit the row.</param>
    /// <param name="style">Their style.</param>
    internal void Write(int column, ReadOnlySpan<byte> text, CellStyle style) =>
        Widen(text, Prepare(column, text.Length, style));

    /// <summary>Writes one character.</summary>
    /// <param name="column">The first cell.</param>
    /// <param name="scalar">The code point.</param>
    /// <param name="width">1 or 2; that many cells must exist.</param>
    /// <param name="style">Its style.</param>
    internal void Write(int column, int scalar, int width, CellStyle style)
    {
        var cells = Prepare(column, width, style);
        if (width == 1)
        {
            cells[0] = (uint)scalar | CellText.NarrowText;
        }
        else
        {
            cells[1] = CellText.SecondText;
            cells[0] = (uint)scalar | CellText.WideText;
        }
    }

    /// <summary>Replaces the content of a stored cell with one of the same width.</summary>
    /// <param name="column">The cell.</param>
    /// <param name="text">The content.</param>
    internal void Replace(int column, uint text) => _text[column] = text;

    /// <summary>Erases cells. Erasing the last one also ends <see cref="Wrapped"/>.</summary>
    /// <param name="from">The first cell.</param>
    /// <param name="to">The cell after the last one.</param>
    /// <param name="style">The style of the erased cells.</param>
    internal void Erase(int from, int to, CellStyle style)
    {
        ClearPictures(from, to);
        Split(from, style);
        var filled = _fillText == CellText.Blank && _fillStyle == style;
        if (to < Columns)
        {
            Split(to, style);
            if (from < Used || !filled)
            {
                Set(from, to, style);
            }
            return;
        }
        if (from > Used && !filled)
        {
            Extend(from);
        }
        Used = Math.Min(Used, from);
        IsStyled &= Used > 0;
        Wrapped = false;
        _fillText = CellText.Blank;
        _fillStyle = style;
    }

    /// <summary>Moves cells to the right; those pushed past the end are lost.</summary>
    /// <param name="at">Where blank cells appear.</param>
    /// <param name="end">The cell after the last one that moves.</param>
    /// <param name="count">The number of blank cells, at most <c>end - at</c>.</param>
    /// <param name="style">The style of the blank cells.</param>
    internal void Insert(int at, int end, int count, CellStyle style)
    {
        Split(at, style);
        Split(end - count, style);
        Split(end, style);
        Extend(end);
        Move(at, at + count, end - at - count);
        Set(at, at + count, style);
        HasGap &= end < Columns;
        Trim(end, _fillText, _fillStyle);
    }

    /// <summary>
    /// Removes cells and moves the rest to the left. Blank cells in the last column also end
    /// <see cref="Wrapped"/>.
    /// </summary>
    /// <param name="at">The first cell removed.</param>
    /// <param name="end">The cell after the last one that moves.</param>
    /// <param name="count">The number of cells, at most <c>end - at</c>.</param>
    /// <param name="style">The style of the blank cells that appear before <paramref name="end"/>.</param>
    internal void Delete(int at, int end, int count, CellStyle style)
    {
        Split(at, style);
        Split(at + count, style);
        Split(end, style);
        Extend(end);
        Move(at + count, at, end - at - count);
        Set(end - count, end, style);
        Wrapped &= end < Columns;
        Trim(end, CellText.Blank, style);
    }

    /// <summary>
    /// Copies cells from another row. The caller first cuts both rows at both ends with
    /// <see cref="Split"/>.
    /// </summary>
    /// <param name="source">The other row, of the same width.</param>
    /// <param name="from">The first cell.</param>
    /// <param name="to">The cell after the last one.</param>
    internal void Copy(Row source, int from, int to)
    {
        source.Extend(to);
        Extend(to);
        if (source._pictures is { } pictures)
        {
            _pictures ??= new RowPictures(Columns, pictures.Store);
            _pictures.Put(from, pictures.Parts[from..to]);
            DropPictures();
        }
        else
        {
            ClearPictures(from, to);
        }
        source._text.AsSpan(from..to).CopyTo(_text.AsSpan(from));
        if (source.IsStyled)
        {
            UseStyles();
            source._style.AsSpan(from..to).CopyTo(_style.AsSpan(from));
        }
        else if (IsStyled)
        {
            _style.AsSpan(from..to).Clear();
        }
    }

    /// <summary>Blanks a wide character that lies on both sides of a cell's left edge.</summary>
    /// <param name="column">The cell; the end of the row is allowed.</param>
    /// <param name="style">The style of the two blanks.</param>
    internal void Split(int column, CellStyle style)
    {
        if (column < Used && (_text[column] & CellText.Second) != 0)
        {
            Set(column - 1, column + 1, style);
        }
    }

    /// <summary>Sets the style of cells about to be written and returns their content.</summary>
    private Span<uint> Prepare(int column, int count, CellStyle style)
    {
        var end = column + count;
        if (column < Used)
        {
            // The halves outside the new text take the background of the pen, as in xterm.
            Split(column, style.Erased);
            Split(end, style.Erased);
        }
        else if (column > Used)
        {
            Extend(column);
        }
        Used = Math.Max(Used, end);
        HasGap &= end < Columns;
        ClearPictures(column, end);
        if (!style.IsDefault)
        {
            UseStyles();
        }
        if (IsStyled)
        {
            _style.AsSpan(column, count).Fill(style);
        }
        return _text.AsSpan(column, count);
    }

    /// <summary>Stores cells up to a column, so that they can be changed one by one.</summary>
    private void Extend(int to)
    {
        if (to <= Used)
        {
            return;
        }
        _text.AsSpan(Used..to).Fill(_fillText);
        if (!_fillStyle.IsDefault)
        {
            UseStyles();
        }
        if (IsStyled)
        {
            _style.AsSpan(Used..to).Fill(_fillStyle);
        }
        Used = to;
    }

    /// <summary>Small enough to be compiled into its callers, because most rows have no picture.</summary>
    private void ClearPictures(int from, int to)
    {
        if (_pictures != null)
        {
            RemovePictures(_pictures, from, to);
        }
    }

    private void RemovePictures(RowPictures pictures, int from, int to)
    {
        pictures.Clear(from, to);
        DropPictures();
    }

    private void DropPictures() => _pictures = _pictures is { Count: > 0 } ? _pictures : null;

    /// <summary>Blanks cells, storing those before <paramref name="to"/>.</summary>
    private void Set(int from, int to, CellStyle style)
    {
        Extend(to);
        ClearPictures(from, to);
        _text.AsSpan(from..to).Clear();
        if (!style.IsDefault)
        {
            UseStyles();
        }
        if (IsStyled)
        {
            _style.AsSpan(from..to).Fill(style);
        }
    }

    private void Move(int from, int to, int count)
    {
        _pictures?.Put(to, _pictures.Parts.Slice(from, count));
        _text.AsSpan(from, count).CopyTo(_text.AsSpan(to));
        if (IsStyled)
        {
            _style.AsSpan(from, count).CopyTo(_style.AsSpan(to));
        }
    }

    /// <summary>
    /// Drops stored cells at the end that equal the fill, so that a row edited often stays short.
    /// </summary>
    /// <param name="end">Where the change ended. Only a change up to the last column can trim.</param>
    /// <param name="text">The fill to use; no cell uses the old one, as all are stored.</param>
    /// <param name="style">The style of the fill.</param>
    private void Trim(int end, uint text, CellStyle style)
    {
        if (end < Columns)
        {
            return;
        }
        (_fillText, _fillStyle) = (text, style);
        var kept = _text.AsSpan(0, Used).LastIndexOfAnyExcept(text) + 1;
        if (IsStyled)
        {
            kept += _style.AsSpan(kept..Used).LastIndexOfAnyExcept(style) + 1;
        }
        else if (!style.IsDefault)
        {
            return;
        }
        Used = kept;
        IsStyled &= Used > 0;
    }

    private void UseStyles()
    {
        if (!IsStyled)
        {
            _style.AsSpan(0, Used).Clear();
            IsStyled = true;
        }
    }

    private static void Widen(ReadOnlySpan<byte> text, Span<uint> cells)
    {
        var at = 0;
        var flags = Vector128.Create(CellText.NarrowText);
        for (; at + Vector128<byte>.Count <= text.Length; at += Vector128<byte>.Count)
        {
            var (low, high) = Vector128.Widen(Vector128.Create(text[at..]));
            var target = cells.Slice(at, Vector128<byte>.Count);
            var (first, second) = Vector128.Widen(low);
            var (third, fourth) = Vector128.Widen(high);
            (first | flags).CopyTo(target);
            (second | flags).CopyTo(target[4..]);
            (third | flags).CopyTo(target[8..]);
            (fourth | flags).CopyTo(target[12..]);
        }
        for (; at < text.Length; at++)
        {
            cells[at] = text[at] | CellText.NarrowText;
        }
    }
}
