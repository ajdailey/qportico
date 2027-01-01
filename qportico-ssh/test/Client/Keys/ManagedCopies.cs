using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Counts the arrays of numbers or characters and the strings of this process that have a secret in them, those that
/// nothing refers to included. While it exists the garbage collector does not run, so an array that was let go of stays
/// as it was. Only Linux shows a process its memory.
/// </summary>
internal sealed class ManagedCopies : IDisposable
{
    private const ulong _mask = 0x5A5A5A5A5A5A5A5A;

    /// <summary>The type and the length, in front of the content of an array.</summary>
    private const int _header = 2 * sizeof(ulong);

    /// <summary>How far in front of a secret its array may start, header included.</summary>
    private const int _lookBack = 8_192;

    /// <summary>The bytes of an element by the type of the array, and 0 for a string.</summary>
    private static readonly Dictionary<ulong, int> _sizes = new()
    {
        [Type<byte[]>()] = sizeof(byte),
        [Type<char[]>()] = sizeof(char),
        [Type<int[]>()] = sizeof(int),
        [Type<uint[]>()] = sizeof(uint),
        [Type<ulong[]>()] = sizeof(ulong),
        [Type<string>()] = 0,
    };

    /// <summary>What the test may allocate until the end.</summary>
    private const long _mostAllocated = 64L << 20;

    /// <summary>
    /// One for all tests, which run one at a time: enough large pinned arrays start a collection, and nothing holds
    /// that one back.
    /// </summary>
    private static readonly byte[] _part = GC.AllocateArray<byte>(1 << 20, pinned: true);

    private readonly byte[][] _masked;
    private HashSet<long>[] _known;

    /// <param name="secrets">What to look for. The caller's own arrays count, too, unless it clears them.</param>
    internal ManagedCopies(params byte[][] secrets)
    {
        // Under the mask they are no copies themselves.
        _masked =
        [
            .. secrets.Select(each =>
                each.Select(value => (byte)(value ^ (_mask & 0xFF))).ToArray()
            ),
        ];
        GC.Collect();
        Assert.True(GC.TryStartNoGCRegion(_mostAllocated));
        _known = Find();
    }

    /// <summary>
    /// How many arrays have each secret that did not have it at the last call. Older ones can go: new arrays take the
    /// place of those the last collection has freed.
    /// </summary>
    internal int[] CountNew()
    {
        var found = Find();
        int[] counts = [.. found.Zip(_known, (now, before) => now.Except(before).Count())];
        _known = found;
        return counts;
    }

    private static ulong Type<T>() => (ulong)typeof(T).TypeHandle.Value;

    private HashSet<long>[] Find()
    {
        HashSet<long>[] found = [.. _masked.Select(_ => new HashSet<long>())];
        var own = Marshal.UnsafeAddrOfPinnedArrayElement(_part, 0).ToInt64();
        using var memory = File.OpenHandle("/proc/self/mem");
        foreach (var (from, to, isUsed) in Heap(own))
        {
            if (!isUsed)
            {
                continue;
            }
            if (own >= from && own < to)
            {
                Find(memory, from, own, found);
                Find(memory, own + _part.Length, to, found);
            }
            else
            {
                Find(memory, from, to, found);
            }
        }
        Assert.Equal(GCLatencyMode.NoGCRegion, GCSettings.LatencyMode);
        return found;
    }

    /// <summary>
    /// The parts of the collector's memory, which it reserves in one piece. What a library has elsewhere is no array,
    /// though it can look like one.
    /// </summary>
    /// <param name="inside">An address in it.</param>
    private static List<(long From, long To, bool IsUsed)> Heap(long inside)
    {
        var piece = new List<(long From, long To, bool IsUsed)>();
        foreach (var line in File.ReadAllLines("/proc/self/maps"))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ends = fields[0].Split('-');
            var from = long.Parse(ends[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var to = long.Parse(ends[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            // Address, rights, offset, device and number; a file or a stack has a name behind them.
            var isNamed = fields.Length > 5;
            if (isNamed || piece.Count == 0 || piece[^1].To != from)
            {
                if (piece.Count > 0 && piece[0].From <= inside && inside < piece[^1].To)
                {
                    return piece;
                }
                piece.Clear();
            }
            if (!isNamed)
            {
                piece.Add((from, to, fields[1].StartsWith("rw", StringComparison.Ordinal)));
            }
        }
        throw new InvalidOperationException("The collector's memory is not in the list.");
    }

    public void Dispose()
    {
        if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion)
        {
            GC.EndNoGCRegion();
        }
    }

    private void Find(
        Microsoft.Win32.SafeHandles.SafeFileHandle memory,
        long from,
        long to,
        HashSet<long>[] found
    )
    {
        // Two parts overlap, so that each hit has its header and its end in one of them.
        var step = _part.Length - (2 * _lookBack);
        for (var at = from; at < to; at += step)
        {
            var start = Math.Max(from, at - _lookBack);
            var first = (int)(at - start);
            Span<byte> part = _part.AsSpan(0, (int)Math.Min(_part.Length, to - start));
            try
            {
                part = part[..RandomAccess.Read(memory, part, start)];
            }
            catch (IOException)
            {
                // A page that is not there.
                continue;
            }
            foreach (ref var word in MemoryMarshal.Cast<byte, ulong>(part))
            {
                word ^= _mask;
            }
            for (var i = 0; i < found.Length; i++)
            {
                for (var hit = first; hit < first + step && hit < part.Length; hit++)
                {
                    var next = part[hit..].IndexOf(_masked[i]);
                    if (next < 0 || (hit += next) >= first + step)
                    {
                        break;
                    }
                    if (IsInArray(part, hit, _masked[i].Length))
                    {
                        found[i].Add(start + hit);
                    }
                }
            }
        }
    }

    /// <summary>Tells an array or a string from what is left on a stack or in the state of a library.</summary>
    private static bool IsInArray(ReadOnlySpan<byte> part, int hit, int length)
    {
        for (
            var start = (hit - _header) & ~7;
            start >= Math.Max(hit - _lookBack, 0);
            start -= sizeof(ulong)
        )
        {
            var header = MemoryMarshal.Cast<byte, ulong>(part.Slice(start, _header));
            if (!_sizes.TryGetValue(header[0] ^ _mask, out var size))
            {
                continue;
            }
            var count = header[1] ^ _mask;
            var content = start + _header;
            if (size == 0)
            {
                // A string has only 4 bytes for its length, and its text follows at once.
                (count, size) = ((uint)count, sizeof(char));
                content -= sizeof(uint);
            }
            // A longer one would be no array of a test.
            if (count <= int.MaxValue)
            {
                return content + ((long)count * size) >= hit + length;
            }
        }
        return false;
    }
}
