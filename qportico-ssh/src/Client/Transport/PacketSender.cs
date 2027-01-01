using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Turns messages into packets. Used by one flow at a time: write a message into
/// <see cref="Start"/>, then send it. The stream belongs to the caller.
/// </summary>
/// <param name="stream">The connection, after the version lines.</param>
/// <param name="mostPackets">The packets one key may protect; tests lower it.</param>
internal sealed class PacketSender(Stream stream, uint mostPackets = uint.MaxValue) : IDisposable
{
    /// <summary>Leaves room for the padding, whatever the cipher and the multiple.</summary>
    internal const int LongestPayload = WireLimits.Packet - 256;

    private readonly CipherSlot _slot = new(mostPackets);

    /// <summary>
    /// A message can hold a password: sealing encrypts it in place, and disposing clears one that
    /// was not sent.
    /// </summary>
    private readonly Secret _buffer = new(PacketCipher.BufferSize);

    /// <summary>What our key has protected.</summary>
    internal Traffic Traffic => _slot.Traffic;

    /// <summary>Starts the next message, inside the packet that will carry it.</summary>
    internal WireWriter Start() =>
        new(_buffer.Span.Slice(PacketCipher.PayloadStart, LongestPayload));

    /// <summary>Sends the message written last, with the least padding.</summary>
    /// <param name="length">Its bytes, from <see cref="WireWriter.Length"/>.</param>
    /// <param name="cancel">Ends the wait.</param>
    internal ValueTask SendAsync(int length, CancellationToken cancel) =>
        SendAsync(length, 0, cancel);

    /// <summary>
    /// Sends the message written last. An exception ends the sender, a cancel included: part of the
    /// packet can be on its way.
    /// </summary>
    /// <param name="length">Its bytes, from <see cref="WireWriter.Length"/>.</param>
    /// <param name="multiple">Hides the length; see <see cref="PacketCipher.Seal"/>.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async ValueTask SendAsync(int length, int multiple, CancellationToken cancel)
    {
        try
        {
            var total = _slot.Current.Seal(_slot.Sequence, _buffer.Span, length, multiple);
            _slot.Count(total);
            await stream.WriteAsync(_buffer.Array.AsMemory(0, total), cancel).ConfigureAwait(false);
            await stream.FlushAsync(cancel).ConfigureAwait(false);
        }
        catch
        {
            _slot.Dispose();
            throw;
        }
    }

    /// <summary>Uses new keys from the next packet on; call it after our <c>NEWKEYS</c>.</summary>
    /// <param name="cipher">Belongs to the sender from now on.</param>
    /// <param name="resetSequence">Whether the key exchange is strict.</param>
    internal void SwitchTo(PacketCipher cipher, bool resetSequence) =>
        _slot.SwitchTo(cipher, resetSequence);

    public void Dispose()
    {
        _slot.Dispose();
        _buffer.Dispose();
    }
}
