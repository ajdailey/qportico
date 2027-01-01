using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client;

/// <summary>Random damage for the packets of every cipher.</summary>
public sealed class CipherFuzzTests
{
    public static TheoryData<string> Ciphers => CipherCases.Data;

    /// <summary>
    /// A cipher gets damaged packets, some with a right tag: those are damaged before they are
    /// protected. It must refuse or open each, and never ask for more than the buffer holds.
    /// </summary>
    [Theory]
    [MemberData(nameof(Ciphers))]
    public void A_damaged_packet_gives_only_the_protocol_error(string names)
    {
        var tag = CipherCases.TagSize(names);
        using var sample = CipherCases.CreateSmall(names);
        var mutator = new Mutator(Mutator.Seed, [sample.Send(0, new byte[40])]);
        var random = new SeededRandom(Mutator.Seed);
        var opened = 0;
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var bytes = mutator.Next();
            if (random.Next(4) == 0 && bytes.Length > 16)
            {
                bytes = Honest(names, bytes, random, tag);
            }
            using var receiver = CipherCases.CreateSmall(names);
            try
            {
                receiver.Receive(0, bytes, out var read);
                Assert.InRange(read, 1, PacketCipher.BufferSize);
                opened++;
            }
            catch (ProtocolException)
            {
                // The expected end.
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}");
            }
        }
        // Without these the fuzzing would only show that tags are checked.
        Assert.True(opened > Mutator.Cases / 100, $"{opened} opened");
    }

    /// <summary>A packet with random lengths and a right tag.</summary>
    private static byte[] Honest(string names, byte[] bytes, SeededRandom random, int tag)
    {
        var apart = !CipherCases.Older.Contains(names);
        var size = random.Next(1, 5) * 16;
        var packet = new byte[apart ? 4 + size : size];
        bytes.AsSpan(0, Math.Min(bytes.Length, packet.Length)).CopyTo(packet);
        var length = random.Next(4) == 0 ? random.Next(100) : packet.Length - 4;
        packet[2] = packet[1] = packet[0] = 0;
        packet[3] = (byte)length;
        packet[4] = (byte)random.Next(packet.Length + 4);
        using var sender = CipherCases.CreateSmall(names);
        return CipherCases.Protect(sender, 0, packet, tag);
    }
}
