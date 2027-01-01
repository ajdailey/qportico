namespace QPortico.Launcher.Tests;

/// <summary>
/// Code for <see cref="KeyCopyRules"/> that never runs. A name with <c>Copies</c> breaks the rule, one with
/// <c>Allowed</c> does not.
/// </summary>
internal static class KeyCopyRuleSamples
{
#pragma warning disable CS0649 // The field alone breaks the rule.
    internal static byte[]? CopiesInField;
#pragma warning restore CS0649

    internal static byte[] CopiesByToArray(ReadOnlySpan<byte> key) => key.ToArray();

    internal static object CopiesByClone(Array key) => key.Clone();

    internal static int CopiesToNew(int length) => new byte[length].Length;

    internal static async Task<int> CopiesToNewInAsync(int length)
    {
        await Task.Yield();
        return new uint[length].Length;
    }

    internal static async Task<int> CopiesKeptInAsync(ulong[] key)
    {
        await Task.Yield();
        return key.Length;
    }

    internal static Func<int> CopiesToNewInLambda(int length) => () => new ulong[length].Length;

    internal static int CopiesToPinned(int length) =>
        GC.AllocateArray<byte>(length, pinned: true).Length;

    internal static int CopiesToList(byte first) => new List<byte>(32) { first }.Count;

    internal static long CopiesToStream(ReadOnlySpan<byte> key)
    {
        using var copy = new MemoryStream();
        copy.Write(key);
        return copy.Length;
    }

    internal static void AllowedCopy(ReadOnlySpan<byte> key, Span<byte> target) =>
        key.CopyTo(target);

    internal static int AllowedConstants(int index)
    {
        ReadOnlySpan<byte> table = [1, 2, 3, 4];
        return table[index];
    }
}
