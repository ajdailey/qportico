using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>What one key has protected, in one direction.</summary>
/// <param name="Packets">The packets.</param>
/// <param name="Bytes">Their bytes on the wire.</param>
internal readonly record struct Traffic(uint Packets, long Bytes);

/// <summary>
/// Decides when new keys are due (RFC 4253 Sec 9, RFC 4344 Sec 3), and how often a host may ask for
/// them.
/// </summary>
/// <remarks>
/// The receive flow calls <see cref="Received"/> and <see cref="ReceivedData"/> at any time, and the
/// others while an exchange runs or starts; the send flow calls <see cref="IsDue"/> while none runs.
/// <see cref="SendGate"/> tells the two times apart.
/// </remarks>
internal sealed class RekeyPolicy(TimeProvider time)
{
    /// <summary>The exchanges a host can ask for at once. The budget never holds more.</summary>
    internal const int MostExchanges = 10;

    /// <summary>
    /// This much channel data, in both directions together, pays for one more exchange. 64 KB would let
    /// a host ask without end: the window it uses is granted again. A host that renews after 1 MB on the
    /// wire stays within the budget when half of that is data.
    /// </summary>
    internal const long BytesForOne = 500_000;

    /// <summary>This time pays for one more exchange, too.</summary>
    internal static readonly TimeSpan TimeForOne = TimeSpan.FromSeconds(10);

    private readonly long _start = time.GetTimestamp();
    private long _since = time.GetTimestamp();

    /// <summary>The exchanges a host can still ask for.</summary>
    private int _budget = MostExchanges;

    /// <summary>What data and time have paid for since the start.</summary>
    private long _paid;

    /// <summary>The channel data received. New keys do not reset it.</summary>
    private long _data;
    private volatile bool _receivedEnough;

    /// <summary>What the cipher of each direction allows.</summary>
    private (long Sent, long Received) _cipherBytes = (long.MaxValue, long.MaxValue);

    /// <summary>The bytes one key protects in one direction, unless its cipher allows less.</summary>
    internal long MostBytes { get; init; } = 1L << 30;

    /// <summary>The packets one key protects in one direction.</summary>
    internal uint MostPackets { get; init; } = 1u << 31;

    /// <summary>The time a key is used.</summary>
    internal TimeSpan MostTime { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Whether to ask the host for new keys before the next message.</summary>
    /// <param name="sent">What our key has protected.</param>
    internal bool IsDue(Traffic sent) =>
        _receivedEnough
        || IsOver(sent, _cipherBytes.Sent)
        || time.GetElapsedTime(_since) >= MostTime;

    /// <summary>
    /// Notes what the host's key has protected. The receive flow never asks for new keys itself: it
    /// would wait for the send flow, and the host for the receive flow.
    /// </summary>
    internal void Received(Traffic received)
    {
        if (IsOver(received, _cipherBytes.Received))
        {
            _receivedEnough = true;
        }
    }

    /// <summary>Notes channel data that has arrived.</summary>
    /// <param name="bytes">From <see cref="ChannelData.CountIn"/>.</param>
    internal void ReceivedData(int bytes) => _data += bytes;

    /// <summary>
    /// Takes a request of the host from the budget: each one costs a computation with public keys. Only
    /// channel data and time pay for more. Anything else a host can send for nothing, or have us answer.
    /// </summary>
    /// <param name="sentData">The channel data we have sent on this connection.</param>
    /// <exception cref="ProtocolException">The budget is empty.</exception>
    internal void HostAsks(long sentData)
    {
        var paid =
            (sentData + _data) / BytesForOne + time.GetElapsedTime(_start).Ticks / TimeForOne.Ticks;
        _budget = (int)Math.Min(MostExchanges, _budget + paid - _paid);
        _paid = paid;
        if (_budget == 0)
        {
            throw new ProtocolException(
                "The host asks for new keys too often. Its limit for renewing them is probably too"
                    + " low (RekeyLimit in OpenSSH)."
            );
        }
        _budget--;
    }

    /// <summary>Starts again, with new keys in both directions.</summary>
    /// <param name="algorithms">Whose ciphers the keys are for.</param>
    internal void Renewed(Algorithms algorithms)
    {
        _cipherBytes = (
            PacketCiphers.MostBytes(algorithms.CipherToHost),
            PacketCiphers.MostBytes(algorithms.CipherToClient)
        );
        _since = time.GetTimestamp();
        _receivedEnough = false;
    }

    private bool IsOver(Traffic traffic, long cipherBytes) =>
        traffic.Bytes >= Math.Min(MostBytes, cipherBytes) || traffic.Packets >= MostPackets;
}
