namespace QPortico.Terminal.Engine;

/// <summary>
/// The parameters of a control sequence. A parameter with subparameters, such as <c>4:3</c>, is one
/// parameter: <see cref="Group"/> gives its values.
/// </summary>
internal readonly ref struct Parameters
{
    private readonly ReadOnlySpan<ushort> _values;
    private readonly ReadOnlySpan<ushort> _starts;

    /// <summary>Creates a view.</summary>
    /// <param name="values">All values, subparameters included.</param>
    /// <param name="starts">Where each parameter starts in <paramref name="values"/>.</param>
    internal Parameters(ReadOnlySpan<ushort> values, ReadOnlySpan<ushort> starts)
    {
        _values = values;
        _starts = starts;
    }

    /// <summary>The number of parameters: 0 for <c>CSI m</c>, 2 for <c>CSI ; m</c>.</summary>
    internal int Count => _starts.Length;

    /// <summary>All values, subparameters included, omitted ones as 0.</summary>
    internal ReadOnlySpan<ushort> Values => _values;

    /// <summary>Where each parameter starts in <see cref="Values"/>.</summary>
    internal ReadOnlySpan<ushort> Starts => _starts;

    /// <summary>True when a colon separates any two values.</summary>
    internal bool HasSubparameters => _values.Length > _starts.Length;

    /// <summary>Gives a parameter without subparameters.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <param name="value">
    /// The value, 0 to <see cref="ParameterBuffer.LargestValue"/>; 0 when it is omitted, past the
    /// end or has subparameters.
    /// </param>
    /// <returns>
    /// False when it has subparameters: it then matches no function and is not part of a color
    /// that semicolons separate.
    /// </returns>
    internal bool TryGet(int index, out int value)
    {
        var group = Group(index);
        value = group.Length == 1 ? group[0] : 0;
        return group.Length <= 1;
    }

    /// <summary>
    /// A number in a sequence that takes no subparameters: <paramref name="otherwise"/> when it is
    /// 0, omitted or past the end.
    /// </summary>
    /// <param name="index">The position, from 0.</param>
    /// <param name="otherwise">The default.</param>
    internal int Number(int index, int otherwise = 0) =>
        TryGet(index, out var value) && value != 0 ? value : otherwise;

    /// <summary>
    /// The value and its subparameters, omitted ones as 0; empty when <paramref name="index"/> is
    /// past the end.
    /// </summary>
    /// <param name="index">The position, from 0.</param>
    internal ReadOnlySpan<ushort> Group(int index)
    {
        if ((uint)index >= (uint)_starts.Length)
        {
            return [];
        }
        var end = index + 1 < _starts.Length ? _starts[index + 1] : _values.Length;
        return _values[_starts[index]..end];
    }
}
