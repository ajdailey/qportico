using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Blowfish with the salted, repeated key setup of Provos and Mazieres (1999), as bcrypt-pbkdf runs it.
/// Its table lookups depend on the passphrase, so another program on the same processor could learn from
/// their timing. That is part of the algorithm.
/// </summary>
internal sealed class EksBlowfish : IDisposable
{
    /// <summary>The bytes of the key and of the salt: a SHA-512 hash.</summary>
    internal const int InputSize = 64;

    internal const int OutputSize = 32;

    private const int _words = InputSize / sizeof(uint);
    private const int _rounds = 64;

    private const string _hot =
        "The counters make it many times slower. Known answers check every bit of it.";

    /// <summary>P, then the four tables S.</summary>
    private readonly Secret _state = new(BlowfishTables.Size * sizeof(uint));

    /// <summary>The salt as words, then the key, then zeros in place of a salt.</summary>
    private readonly Secret _inputs = new(3 * InputSize);

    /// <summary>Step 4 of "bcrypt-pbkdf" in the design.</summary>
    /// <param name="key">The hash of the passphrase.</param>
    /// <param name="salt">The hash of the salt, or of the result before.</param>
    /// <param name="output">Receives the result.</param>
    internal void Hash(ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt, Span<byte> output)
    {
        var inputs = MemoryMarshal.Cast<byte, uint>(_inputs.Span);
        var saltWords = inputs[.._words];
        var keyWords = inputs[_words..(2 * _words)];
        var none = inputs[(2 * _words)..];
        Read(salt, saltWords);
        Read(key, keyWords);
        BlowfishTables.Words.CopyTo(State);

        Expand(saltWords, keyWords);
        for (var i = 0; i < _rounds; i++)
        {
            Expand(none, saltWords);
            Expand(none, keyWords);
        }

        var text = "OxychromaticBlowfishSwatDynamite"u8;
        for (var at = 0; at < OutputSize; at += 2 * sizeof(uint))
        {
            var left = BinaryPrimitives.ReadUInt32BigEndian(text[at..]);
            var right = BinaryPrimitives.ReadUInt32BigEndian(text[(at + sizeof(uint))..]);
            for (var i = 0; i < _rounds; i++)
            {
                Encrypt(State, ref left, ref right);
            }
            BinaryPrimitives.WriteUInt32LittleEndian(output[at..], left);
            BinaryPrimitives.WriteUInt32LittleEndian(output[(at + sizeof(uint))..], right);
        }
    }

    public void Dispose()
    {
        _state.Dispose();
        _inputs.Dispose();
    }

    private Span<uint> State => MemoryMarshal.Cast<byte, uint>(_state.Span);

    private static void Read(ReadOnlySpan<byte> bytes, Span<uint> words)
    {
        var reader = new WireReader(bytes);
        foreach (ref var word in words)
        {
            word = reader.ReadUInt32();
        }
        reader.End();
    }

    /// <summary><c>ExpandKey</c>; a salt of zeros is the plain key setup of Blowfish.</summary>
    [ExcludeFromCodeCoverage(Justification = _hot)]
    private void Expand(ReadOnlySpan<uint> salt, ReadOnlySpan<uint> key)
    {
        var state = State;
        for (var i = 0; i < BlowfishTables.Subkeys; i++)
        {
            state[i] ^= key[i % _words];
        }
        uint left = 0;
        uint right = 0;
        for (var i = 0; i < state.Length; i += 2)
        {
            left ^= salt[i % _words];
            right ^= salt[(i + 1) % _words];
            Encrypt(state, ref left, ref right);
            state[i] = left;
            state[i + 1] = right;
        }
    }

    [ExcludeFromCodeCoverage(Justification = _hot)]
    private static void Encrypt(ReadOnlySpan<uint> state, ref uint left, ref uint right)
    {
        var p = state[..BlowfishTables.Subkeys];
        var s = state[BlowfishTables.Subkeys..];
        var s1 = s[..BlowfishTables.TableSize];
        var s2 = s.Slice(BlowfishTables.TableSize, BlowfishTables.TableSize);
        var s3 = s.Slice(2 * BlowfishTables.TableSize, BlowfishTables.TableSize);
        var s4 = s.Slice(3 * BlowfishTables.TableSize, BlowfishTables.TableSize);
        var l = left;
        var r = right;
        for (var i = 0; i < 16; i += 2)
        {
            l ^= p[i];
            r ^= F(l, s1, s2, s3, s4);
            r ^= p[i + 1];
            l ^= F(r, s1, s2, s3, s4);
        }
        left = r ^ p[17];
        right = l ^ p[16];
    }

    [ExcludeFromCodeCoverage(Justification = _hot)]
    private static uint F(
        uint x,
        ReadOnlySpan<uint> s1,
        ReadOnlySpan<uint> s2,
        ReadOnlySpan<uint> s3,
        ReadOnlySpan<uint> s4
    ) =>
        unchecked(((s1[(byte)(x >> 24)] + s2[(byte)(x >> 16)]) ^ s3[(byte)(x >> 8)]) + s4[(byte)x]);
}
