using System.Runtime.Intrinsics;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code for <see cref="VectorRules"/> that never runs. A name with <c>Moves</c> breaks the rule, one with
/// <c>Allowed</c> does not.
/// </summary>
internal static class VectorRuleSamples
{
    internal static Vector128<byte> MovesBytes(Vector128<byte> value) =>
        Vector128.Shuffle(value, Vector128<byte>.Zero);

    internal static Func<Vector128<sbyte>, Vector128<sbyte>> MovesSignedBytesInLambda() =>
        value => Vector128.Shuffle(value, Vector128<sbyte>.Zero);

    internal static async Task<byte> MovesBytesInAsync(byte[] bytes)
    {
        await Task.Yield();
        return Vector128.Shuffle(Vector128.Create(bytes), Vector128<byte>.Zero)[0];
    }

    internal static Vector128<uint> AllowedNumbers(Vector128<uint> value) =>
        Vector128.Shuffle(value, Vector128<uint>.Zero);
}
