using System.Buffers.Binary;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// BouncyCastle's ChaCha20 with a 64-bit nonce, keyed from a buffer of ours. Its <c>Init</c> takes a
/// <see cref="KeyParameter"/>, which keeps two copies of the key that nothing clears.
/// </summary>
internal sealed class ChaChaStream : ChaChaEngine
{
    internal const int KeySize = 32;

    private const int _nonceSize = sizeof(ulong);

    private static readonly byte[] _noKey = new byte[KeySize];
    private static readonly byte[] _noNonce = new byte[_nonceSize];

    private readonly byte[] _nonce = new byte[_nonceSize];

    internal ChaChaStream()
        : base(20) =>
        // The engine wants one call before its first use.
        Init(true, new ParametersWithIV(new KeyParameter(_noKey), _noNonce));

    /// <summary>Goes to the start of the stream of a key and a number.</summary>
    internal void Start(Secret key, ulong number)
    {
        BinaryPrimitives.WriteUInt64BigEndian(_nonce, number);
        SetKey(key.Array, _nonce);
        Reset();
    }

    /// <summary>
    /// Takes the key out. Call it after each use: the engine's state is not pinned, and a garbage collection that
    /// moves it leaves the old bytes. One between <see cref="Start"/> and here leaves the key: the library makes the
    /// state itself and gives no access to it.
    /// </summary>
    internal void Clear()
    {
        SetKey(_noKey, _noNonce);
        Reset();
    }

    /// <summary>Takes out the key and the last block of the stream.</summary>
    internal void ClearAll()
    {
        Clear();
        ReturnByte(0);
    }
}
