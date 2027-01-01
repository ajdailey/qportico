using System.Numerics;
using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// AES in counter mode (RFC 4344 Sec 4), which .NET lacks: encrypts a counter block by block and
/// joins the result with the data. The counter goes on from one packet to the next.
/// </summary>
internal sealed class AesCounter : IDisposable
{
    internal const int BlockSize = 16;

    private const int _chunk = 64 * BlockSize;

    private readonly Aes _aes = Aes.Create();
    private readonly ICryptoTransform _encryptor;
    private readonly Secret _next;
    private readonly Secret _counters = new(_chunk);
    private readonly Secret _stream = new(_chunk);

    internal AesCounter(ReadOnlySpan<byte> key, ReadOnlySpan<byte> counter)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(counter.Length, BlockSize);
#pragma warning disable CA5358 // Counter mode encrypts each counter once; .NET has no CTR mode.
        _aes.Mode = CipherMode.ECB;
#pragma warning restore CA5358
        _aes.Padding = PaddingMode.None;
        _aes.SetKey(key);
        _encryptor = _aes.CreateEncryptor();
        _next = new Secret(counter);
    }

    /// <summary>Encrypts or decrypts whole blocks in place.</summary>
    internal void Apply(Span<byte> data)
    {
        if (data.Length % BlockSize != 0)
        {
            throw new ArgumentException("The data has a part of a block.", nameof(data));
        }
        // Once: each look at the property checks whether it is disposed.
        var next = _next.Span;
        var counters = _counters.Span;
        while (!data.IsEmpty)
        {
            var part = data[..Math.Min(data.Length, _chunk)];
            for (var at = 0; at < part.Length; at += BlockSize)
            {
                next.CopyTo(counters[at..]);
                Count(next);
            }
            _encryptor.TransformBlock(_counters.Array, 0, part.Length, _stream.Array, 0);
            Join(part, _stream.Span[..part.Length]);
            data = data[part.Length..];
        }
    }

    public void Dispose()
    {
        _encryptor.Dispose();
        _aes.Dispose();
        _next.Dispose();
        _counters.Dispose();
        _stream.Dispose();
    }

    /// <summary>Adds one to a number of 128 bits, high byte first.</summary>
    private static void Count(Span<byte> counter)
    {
        for (var i = counter.Length - 1; i >= 0 && unchecked(++counter[i]) == 0; i--) { }
    }

    private static void Join(Span<byte> data, ReadOnlySpan<byte> stream)
    {
        var at = 0;
        for (; at <= data.Length - Vector<byte>.Count; at += Vector<byte>.Count)
        {
            (new Vector<byte>(data[at..]) ^ new Vector<byte>(stream[at..])).CopyTo(data[at..]);
        }
        for (; at < data.Length; at++)
        {
            data[at] ^= stream[at];
        }
    }
}
