using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QPortico.Core.Security;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Secret bytes for the client: a <see cref="SecretBytes"/>, which owns and clears the array, with the array
/// itself for library calls. Its text form never holds the bytes.
/// </summary>
/// <remarks>
/// The garbage collector clears the bytes of a secret that nothing refers to, also while a span or the array is
/// in use. Hold the secret in a <c>using</c> or in a field of something that is disposed later.
/// </remarks>
internal sealed class Secret : IDisposable
{
    private static readonly AsyncLocal<Action<Secret>?> _made = new();

    private readonly SecretBytes _owner;
    private readonly byte[] _array;

    /// <summary>
    /// Tells a test about each secret made in its flow and in what that starts; null in the program.
    /// </summary>
    internal static Action<Secret>? Made
    {
        get => _made.Value;
        set => _made.Value = value;
    }

    /// <summary>Makes a buffer of zeros for the caller to fill.</summary>
    internal Secret(int length)
    {
        _owner = new SecretBytes(length);
        _array = MemoryMarshal.TryGetArray<byte>(_owner.Memory, out var part)
            ? part.Array!
            : throw new InvalidOperationException("The bytes are in no array.");
        Made?.Invoke(this);
    }

    /// <summary>Copies the bytes; the caller clears its own.</summary>
    internal Secret(ReadOnlySpan<byte> value)
        : this(value.Length) => value.CopyTo(_array);

    internal int Length => _array.Length;

    internal Span<byte> Span => _owner.Span;

    /// <summary>The array itself, for a library call that takes no span.</summary>
    internal byte[] Array
    {
        get
        {
            // Throws after the end.
            _ = _owner.Span;
            return _array;
        }
    }

    /// <summary>
    /// Clears bytes. The compiler can remove <c>Array.Clear</c> and <c>Span.Clear</c> when nothing reads the bytes
    /// afterwards, so no code of the client calls them.
    /// </summary>
    internal static void Clear(Span<byte> bytes) => CryptographicOperations.ZeroMemory(bytes);

    /// <summary>Copies an array from a library and clears it.</summary>
    internal static Secret Take(byte[] value)
    {
        try
        {
            return new Secret(value);
        }
        finally
        {
            Clear(value);
        }
    }

    public override string ToString() => "(secret)";

    public void Dispose() => _owner.Dispose();
}
