using System.Reflection;
using System.Runtime.CompilerServices;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>What is cleared when something fails, is dropped, or is not a <see cref="Secret"/> itself.</summary>
public sealed class ClearingTests
{
    /// <summary>The second key of the packet fails after the first is in the library's engine.</summary>
    [Fact]
    public void A_failure_in_a_packet_takes_the_key_out_of_the_stream()
    {
        using var cipher = new ChaChaCipher([.. Enumerable.Repeat((byte)7, ChaChaCipher.KeySize)]);
        ((Secret)Field(cipher, "_packetKey")).Dispose();

        Assert.Throws<ObjectDisposedException>(() => cipher.Protect(0, new byte[100]));

        var state = (uint[])Field(Field(cipher, "_stream"), "engineState");
        Assert.Equal(16, state.Length);
        Assert.DoesNotContain(0x07070707u, state);
    }

    [Fact]
    public void Output_nobody_reads_is_cleared()
    {
        var queue = new ByteQueue();
        queue.Add(Enumerable.Repeat((byte)7, 4 * ByteQueue.SegmentSize).ToArray());
        List<byte[]> segments = [.. (Queue<byte[]>)Field(queue, "_segments")];
        Assert.Equal(4, segments.Count);

        // The first becomes the spare one, and the second is dropped at once.
        queue.Take(new byte[2 * ByteQueue.SegmentSize]);
        Assert.False(segments[1].AsSpan().ContainsAnyExcept((byte)0));
        queue.Clear();

        Assert.All(segments, each => Assert.False(each.AsSpan().ContainsAnyExcept((byte)0)));
    }

    /// <summary>One nobody disposed is cleared all the same, by its <c>SecretBytes</c>.</summary>
    [Fact]
    public void A_dropped_secret_is_cleared_once_it_is_collected()
    {
        var bytes = Drop();

        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.Equal(new byte[3], bytes);

        [MethodImpl(MethodImplOptions.NoInlining)]
#pragma warning disable CA2000 // What the test is about.
        static byte[] Drop() => new Secret([1, 2, 3]).Array;
#pragma warning restore CA2000
    }

    private static object Field(object value, string name)
    {
        for (var type = value.GetType(); type is not null; type = type.BaseType)
        {
            const BindingFlags own =
                BindingFlags.Instance
                | BindingFlags.NonPublic
                | BindingFlags.Public
                | BindingFlags.DeclaredOnly;
            if (type.GetField(name, own) is { } field)
            {
                return field.GetValue(value)!;
            }
        }
        throw new ArgumentException($"There is no field {name}.", nameof(name));
    }
}
