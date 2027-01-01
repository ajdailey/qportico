using System.Buffers;
using System.Runtime.InteropServices;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code for <see cref="PinRules"/> that never runs. A name with <c>Pins</c> breaks the rule, one with
/// <c>Allowed</c> does not.
/// </summary>
internal static class PinRuleSamples
{
    internal static void PinsMemory(Memory<char> text)
    {
        using var handle = text.Pin();
    }

    internal static object PinsReadOnlyMemory(ReadOnlyMemory<byte> bytes) => bytes.Pin();

    internal static async Task PinsMemoryInAsync(Memory<char> text)
    {
        await Task.Yield();
        using var handle = text.Pin();
    }

    internal static Func<Memory<byte>, IDisposable> PinsMemoryInLambda() => bytes => bytes.Pin();

    internal static void PinsThroughAnInterface(IPinnable text) => text.Pin(0);

    internal static void PinsThroughAManager(MemoryManager<char> text) => text.Pin();

    internal static unsafe object PinsByHandle(nint address) => new MemoryHandle((void*)address);

    internal static void PinsWithTypedHandle(char[] text)
    {
        using var handle = new PinnedGCHandle<char[]>(text);
    }

    internal static unsafe char PinsFixed(char[] text)
    {
        fixed (char* first = text)
        {
            return *first;
        }
    }

    internal static unsafe char PinsFixedSpan(ReadOnlySpan<char> text)
    {
        fixed (char* first = text)
        {
            return *first;
        }
    }

    internal static async Task<char> PinsFixedInAsync(char[] text)
    {
        await Task.Yield();
        unsafe
        {
            fixed (char* first = text)
            {
                return *first;
            }
        }
    }

    internal static char[] AllowedPinnedArray() => GC.AllocateArray<char>(16, pinned: true);

    internal static Span<char> AllowedSpan(Memory<char> text) => text.Span;
}
