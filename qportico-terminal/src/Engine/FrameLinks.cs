using System.Collections.Immutable;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Collects the links of one frame. The numbers in cells belong to the terminal's table or to one
/// stored row and can later name another link, so a frame gets numbers and addresses of its own.
/// </summary>
internal sealed class FrameLinks
{
    /// <summary>The numbers of the frame by those of <see cref="_source"/>.</summary>
    private readonly Dictionary<uint, ushort> _numbers = [];

    /// <summary>The links of the frame; limits their number and their size.</summary>
    private LinkTable? _links;
    private IRowText? _source;

    /// <summary>Starts a row, whose cells can have other numbers for the same links.</summary>
    /// <param name="source">What the cells refer to.</param>
    internal void StartRow(IRowText source)
    {
        // The rows of the screen share their numbers; a stored row has its own.
        if (source is RowText || source != _source)
        {
            _numbers.Clear();
            _source = source;
        }
    }

    /// <summary>Gives the frame's number for a link of the row.</summary>
    /// <param name="link">The number in the row; 0 for none.</param>
    /// <returns>The number, or 0 for none and when the frame has no room.</returns>
    internal ushort Number(uint link)
    {
        if (link == 0)
        {
            return 0;
        }
        if (!_numbers.TryGetValue(link, out var number))
        {
            _links ??= new LinkTable(ushort.MaxValue);
            number = (ushort)_links.Add(_source!.Link(link));
            _numbers.Add(link, number);
        }
        return number;
    }

    /// <summary>Gives the links in the order of their numbers and starts another frame.</summary>
    internal ImmutableArray<TerminalLink> Take()
    {
        _numbers.Clear();
        _source = null;
        if (_links is not { } links)
        {
            return [];
        }
        _links = null;
        var taken = ImmutableArray.CreateBuilder<TerminalLink>(links.Count);
        for (var number = 1u; number <= links.Count; number++)
        {
            var link = links.Read(number);
            var end = link.IndexOf(LinkCommand.Separator);
            taken.Add(
                new TerminalLink(Encoding.ASCII.GetString(end < 0 ? link : link[..end]), end >= 0)
            );
        }
        return taken.MoveToImmutable();
    }
}
