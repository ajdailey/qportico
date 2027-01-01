using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>The cipher of one direction, with the sequence number and the count of its packets.</summary>
/// <param name="mostPackets">
/// The packets one key may protect. Below 2^32 no sequence number comes twice under a key, which
/// ChaCha20-Poly1305 needs, and none wraps before the first keys.
/// </param>
internal sealed class CipherSlot(uint mostPackets) : IDisposable
{
    private const string _ended = "The connection has ended after an error.";

    private PacketCipher? _cipher = new PlainCipher();

    /// <summary>The number of the next packet.</summary>
    internal uint Sequence { get; private set; }

    /// <summary>What the key has protected.</summary>
    internal Traffic Traffic { get; private set; }

    /// <summary>The cipher for the next packet.</summary>
    /// <exception cref="ProtocolException">The key has protected all the packets it may.</exception>
    /// <exception cref="IOException">The direction has ended.</exception>
    internal PacketCipher Current
    {
        get
        {
            if (_cipher is null)
            {
                throw new IOException(_ended);
            }
            return Traffic.Packets < mostPackets
                ? _cipher
                : throw new ProtocolException($"One key has protected {Traffic.Packets} packets.");
        }
    }

    /// <summary>Counts a packet that was opened or sealed.</summary>
    /// <param name="bytes">Its bytes on the wire.</param>
    internal void Count(int bytes)
    {
        Traffic = new Traffic(Traffic.Packets + 1, Traffic.Bytes + bytes);
        Sequence = unchecked(Sequence + 1);
    }

    /// <summary>Puts new keys in and disposes the old ones.</summary>
    /// <param name="cipher">Belongs to this object from now on.</param>
    /// <param name="resetSequence">Whether the key exchange is strict, so numbers start at 0.</param>
    /// <exception cref="IOException">The direction has ended, and new keys do not revive it.</exception>
    internal void SwitchTo(PacketCipher cipher, bool resetSequence)
    {
        if (_cipher is null)
        {
            cipher.Dispose();
            throw new IOException(_ended);
        }
        _cipher.Dispose();
        _cipher = cipher;
        Traffic = default;
        if (resetSequence)
        {
            Sequence = 0;
        }
    }

    /// <summary>Ends the direction.</summary>
    public void Dispose()
    {
        _cipher?.Dispose();
        _cipher = null;
    }
}
