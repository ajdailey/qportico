using System.Buffers;
using System.Security;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="ClearingRules"/> and never runs. The first word of a name is the rule
/// it breaks; <c>Allowed</c> breaks none.
/// </summary>
internal static class ClearingRuleSamples
{
    internal static void RemovableArray(byte[] key) => Array.Clear(key);

    internal static void RemovablePart(byte[] key) => Array.Clear(key, 0, 1);

    internal static void RemovableSpan(Span<byte> key) => key.Clear();

    internal static void RemovableCharacters(char[] text) => text.AsSpan().Clear();

    internal static async Task RemovableInAsync(byte[] key)
    {
        await Task.Yield();
        key.AsSpan().Clear();
    }

    internal static async Task RemovableArrayInAsync(byte[] key)
    {
        try
        {
            await Task.Yield();
        }
        finally
        {
            Array.Clear(key);
        }
    }

    internal static Action RemovableInLambda(byte[] key) => () => Array.Clear(key);

    internal static byte[] HomeShared() => ArrayPool<byte>.Shared.Rent(1);

    internal static IMemoryOwner<char> HomeSharedMemory() => MemoryPool<char>.Shared.Rent(1);

    internal static object HomePoolOfOurOwn() => ArrayPool<byte>.Create();

    internal static async Task HomeSharedInAsync()
    {
        var key = ArrayPool<byte>.Shared.Rent(1);
        await Task.Yield();
        ArrayPool<byte>.Shared.Return(key, clearArray: true);
    }

    internal static object HomeSecureString() => new SecureString();

    internal static async Task HomeSecureStringInAsync(SecureString text)
    {
        await Task.Yield();
        text.AppendChar('a');
    }

    internal static void OtherArgon2(byte[] key) =>
        new Argon2BytesGenerator().GenerateBytes(key, key);

    internal static async Task OtherArgon2InAsync(byte[] key)
    {
        await Task.Yield();
        new Argon2BytesGenerator().GenerateBytes(key, key);
    }

    internal static object OtherArgon2Costs() => new Argon2Parameters.Builder().Build();

    internal static int StackBytes()
    {
        Span<byte> key = stackalloc byte[8];
        return key.IndexOf((byte)1);
    }

    internal static async Task<int> StackInAsync(int size)
    {
        await Task.Yield();
        Span<byte> key = stackalloc byte[size];
        return key.IndexOf((byte)1);
    }

    internal static void AllowedClearing(byte[] key) => CryptographicOperations.ZeroMemory(key);

    internal static void AllowedCollection(List<string> names) => names.Clear();
}
