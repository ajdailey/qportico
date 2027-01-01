using System.Runtime.InteropServices;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The characters with combining marks and the links of a single row, so that the row does not
/// depend on the terminal's tables. <see cref="RowPacker"/> stores the two areas as they are.
/// </summary>
internal sealed class RowText : IRowText
{
    /// <summary>
    /// The most bytes for links. The first link past it and all later ones are dropped, so that a row
    /// always fits a page and a sequence that stores a whole screen ends soon.
    /// </summary>
    internal const int MostLinkBytes = 16_384;

    /// <summary>
    /// The most different links. Each new one is compared with those before it.
    /// </summary>
    internal const int MostLinks = 256;

    /// <summary>
    /// The most code points in characters with marks, for the same reasons. A character past it
    /// loses its marks.
    /// </summary>
    internal const int MostMarks = 4096;

    /// <summary>Marks the last code point of a character.</summary>
    private const uint End = 1u << 31;

    private uint[] _marks = [];
    private int _markCount;

    /// <summary>For each link its length in bytes, then the bytes, filled up to a whole word.</summary>
    private uint[] _links = [];
    private int _linkWords;
    private bool _isClosed;
    private int[] _starts = [];
    private int[] _hashes = [];

    /// <summary>True when it takes no further link.</summary>
    internal bool IsFull { get; private set; }

    /// <summary>The number of links.</summary>
    internal int Links { get; private set; }

    /// <summary>True when a character has marks.</summary>
    internal bool HasMarks => _markCount > 0;

    /// <summary>The code points of all characters with marks.</summary>
    internal ReadOnlySpan<uint> MarkArea => _marks.AsSpan(0, _markCount);

    /// <summary>All links.</summary>
    internal ReadOnlySpan<uint> LinkArea => _links.AsSpan(0, _linkWords);

    /// <summary>Forgets all.</summary>
    internal void Clear()
    {
        _markCount = _linkWords = Links = 0;
        IsFull = _isClosed = false;
    }

    /// <summary>Forgets all and takes no marks and links until the next call of <see cref="Clear"/>.</summary>
    internal void Close()
    {
        Clear();
        IsFull = _isClosed = true;
    }

    /// <summary>Takes over what another instance stored.</summary>
    /// <param name="marks">Its <see cref="MarkArea"/>.</param>
    /// <param name="links">Its <see cref="LinkArea"/>.</param>
    internal void Load(ReadOnlySpan<uint> marks, ReadOnlySpan<uint> links)
    {
        Clear();
        marks.CopyTo(Take(ref _marks, ref _markCount, marks.Length));
        links.CopyTo(Take(ref _links, ref _linkWords, links.Length));
        for (var at = 0; at < links.Length; at += Words((int)links[at]))
        {
            Register(at, 0);
        }
    }

    /// <summary>Copies the content of a cell with marks.</summary>
    /// <param name="cell">The content.</param>
    /// <param name="source">The text it belongs to.</param>
    /// <returns>The content of the same cell with this text.</returns>
    internal uint AddMarks(uint cell, IRowText source)
    {
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        var count = source.Read(cell, scalars);
        if (_isClosed || _markCount + count > MostMarks)
        {
            return cell & CellText.Flags | (uint)scalars[0];
        }
        var start = _markCount;
        var marks = Take(ref _marks, ref _markCount, count);
        MemoryMarshal.Cast<int, uint>(scalars[..count]).CopyTo(marks);
        marks[^1] |= End;
        return cell & ~CellText.Value | (uint)start;
    }

    /// <summary>Copies a link; equal ones are stored once.</summary>
    /// <param name="link">The link.</param>
    /// <returns>Its number from 1, or 0 when there is no room or it is empty.</returns>
    internal uint AddLink(ReadOnlySpan<byte> link)
    {
        if (link.IsEmpty || IsFull)
        {
            return 0;
        }
        var code = new HashCode();
        code.AddBytes(link);
        var hash = code.ToHashCode();
        for (var at = 0; at < Links; at++)
        {
            var next = _hashes.AsSpan(at, Links - at).IndexOf(hash);
            if (next < 0)
            {
                break;
            }
            at += next;
            if (Link((uint)at + 1).SequenceEqual(link))
            {
                return (uint)at + 1;
            }
        }
        var words = Words(link.Length);
        if (Links == MostLinks || (_linkWords + words) * sizeof(uint) > MostLinkBytes)
        {
            IsFull = true;
            return 0;
        }
        var start = _linkWords;
        var target = Take(ref _links, ref _linkWords, words);
        target[0] = (uint)link.Length;
        target[^1] = 0;
        link.CopyTo(MemoryMarshal.AsBytes(target[1..]));
        Register(start, hash);
        return (uint)Links;
    }

    /// <inheritdoc/>
    public int Read(uint text, Span<int> scalars)
    {
        var at = (int)(text & CellText.Value);
        if ((text & CellText.Cluster) == 0)
        {
            scalars[0] = at;
            return 1;
        }
        var count = 0;
        uint value;
        do
        {
            value = _marks[at++];
            scalars[count++] = (int)(value & ~End);
        } while ((value & End) == 0);
        return count;
    }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Link(uint number)
    {
        if (number == 0 || number > Links)
        {
            return [];
        }
        var start = _starts[number - 1];
        var length = (int)_links[start];
        return MemoryMarshal.AsBytes(_links.AsSpan(start + 1))[..length];
    }

    private static int Words(int bytes) => 1 + (bytes + sizeof(uint) - 1) / sizeof(uint);

    private void Register(int start, int hash)
    {
        if (Links == _starts.Length)
        {
            var size = Math.Max(4, Links * 2);
            Array.Resize(ref _starts, size);
            Array.Resize(ref _hashes, size);
        }
        (_starts[Links], _hashes[Links]) = (start, hash);
        Links++;
    }

    private static Span<uint> Take(ref uint[] area, ref int used, int count)
    {
        var start = used;
        used += count;
        if (used > area.Length)
        {
            Array.Resize(ref area, Math.Max(used, area.Length * 2));
        }
        return area.AsSpan(start, count);
    }
}
