using System.Buffers;
using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Decodes UTF-8 that may be split between calls. Each maximal subpart of an invalid sequence
/// becomes one U+FFFD.
/// </summary>
internal sealed class Utf8Decoder
{
    /// <summary>What <see cref="Decode"/> gives when the character is not complete.</summary>
    internal const int Incomplete = -1;

    private readonly byte[] _held = new byte[4];
    private int _count;

    /// <summary>True when the start of a character is held.</summary>
    internal bool Holds => _count > 0;

    /// <summary>Reads one character.</summary>
    /// <param name="input">The next bytes, at least one.</param>
    /// <param name="scalar">The code point, or <see cref="Incomplete"/>.</param>
    /// <returns>
    /// The bytes read. 0 when the first one does not continue the held character, which is then
    /// given as U+FFFD.
    /// </returns>
    internal int Decode(ReadOnlySpan<byte> input, out int scalar)
    {
        if (_count > 0)
        {
            return Continue(input[0], out scalar);
        }
        var status = Rune.DecodeFromUtf8(input, out var rune, out var read);
        scalar = rune.Value;
        if (status == OperationStatus.NeedMoreData)
        {
            input[..read].CopyTo(_held);
            _count = read;
            scalar = Incomplete;
        }
        return read;
    }

    private int Continue(byte next, out int scalar)
    {
        _held[_count] = next;
        var status = Rune.DecodeFromUtf8(_held.AsSpan(0, _count + 1), out var rune, out _);
        if (status == OperationStatus.NeedMoreData)
        {
            _count++;
            scalar = Incomplete;
            return 1;
        }
        _count = 0;
        scalar = rune.Value;
        return status == OperationStatus.Done ? 1 : 0;
    }
}
