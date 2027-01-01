namespace QPortico.Terminal.Engine;

/// <summary>
/// The numbers that the links of one row got in a <see cref="RowText"/>. A row can use a link in
/// many places, and this way its address is read once.
/// </summary>
internal sealed class LinkMap
{
    private uint[] _known = [];
    private uint[] _numbers = [];
    private int _count;

    /// <summary>The links looked for since the last call of <see cref="Clear"/>.</summary>
    internal int Lookups { get; private set; }

    /// <summary>Forgets all. Call it for another row and for another target.</summary>
    internal void Clear() => _count = Lookups = 0;

    /// <summary>Gives a link's number in the target and copies the link there when it is new.</summary>
    /// <param name="link">The number in the source; 0 for no link.</param>
    /// <param name="source">Where the link is.</param>
    /// <param name="target">Receives the link.</param>
    /// <returns>The number, or 0 when the target has no room.</returns>
    internal uint Number(uint link, IRowText source, RowText target)
    {
        if (link == 0)
        {
            return 0;
        }
        Lookups++;
        var known = _known.AsSpan(0, _count).IndexOf(link);
        if (known >= 0)
        {
            return _numbers[known];
        }
        var number = target.IsFull ? 0 : target.AddLink(source.Link(link));
        if (number == 0)
        {
            // Not remembered, so that the search stays short.
            return 0;
        }
        if (_count == _known.Length)
        {
            var size = Math.Max(4, _count * 2);
            Array.Resize(ref _known, size);
            Array.Resize(ref _numbers, size);
        }
        (_known[_count], _numbers[_count]) = (link, number);
        _count++;
        return number;
    }
}
