using System.Numerics;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary><c>OpenSshKeyTests</c> has the known answers: files by <c>ssh-keygen</c>.</summary>
public sealed class BcryptPbkdfTests
{
    private const int _rounds = 512;

    /// <summary>The places of two buffers in the order they are made.</summary>
    private const int _key = 0;
    private const int _sum = 6;

    [Fact]
    public void The_start_tables_are_the_digits_of_pi()
    {
        const int bits = 32 * BlowfishTables.Size;
        var digits = PiDigits.Whole(bits) - (3 * BigInteger.Pow(2, bits));
        var expected = digits.ToByteArray(isUnsigned: true, isBigEndian: true);

        var words = BlowfishTables.Words.ToArray();

        Assert.Equal(1_042, words.Length);
        Assert.Equal(
            Convert.ToHexString(expected).PadLeft(8 * words.Length, '0'),
            string.Concat(words.Select(word => $"{word:X8}"))
        );
    }

    /// <summary>The bounds of the design; nothing is computed, so no secret is made.</summary>
    [Theory]
    [InlineData(0, 16, 1, 32)]
    [InlineData(1, 7, 1, 32)]
    [InlineData(1, 65, 1, 32)]
    [InlineData(1, 16, 0, 32)]
    [InlineData(1, 16, 1_025, 32)]
    [InlineData(1, 16, 1, 0)]
    [InlineData(1, 16, 1, 33)]
    [InlineData(1, 16, 1, 68)]
    public void A_value_out_of_its_range_starts_no_work(
        int passphrase,
        int salt,
        int rounds,
        int length
    )
    {
        using var watch = new SecretWatch();

        Assert.ThrowsAny<ArgumentException>(() =>
            BcryptPbkdf.Derive(
                new byte[passphrase],
                new byte[salt],
                rounds,
                length,
                CancellationToken.None
            )
        );

        Assert.Empty(watch.Made);
    }

    [Fact]
    public void Only_the_result_is_left()
    {
        using var watch = new SecretWatch();

        var key = BcryptPbkdf.Derive([1], new byte[16], 1, 48, CancellationToken.None);

        Assert.True(watch.HoldsAnything);
        key.Dispose();
        Assert.False(watch.HoldsAnything);
        Assert.True(watch.Made.Count > 5);
    }

    /// <summary>The cancel comes once a result is in the sum, or once the first block is in the key.</summary>
    [Theory]
    [InlineData(_sum, 1)]
    [InlineData(_key, 3)]
    public void A_cancel_ends_the_work_and_clears_every_buffer(int filled, int hashes)
    {
        using var cancel = new CancellationTokenSource();
        using var watch = new SecretWatch();
        var calls = 0;

        Assert.ThrowsAny<OperationCanceledException>(() =>
            BcryptPbkdf.Derive(
                [1, 2, 3],
                new byte[16],
                rounds: 3,
                length: 48,
                cancel.Token,
                beforeHash: () =>
                {
                    if (calls++ == hashes)
                    {
                        Assert.True(watch.Made[filled].AsSpan().ContainsAnyExcept((byte)0));
                        cancel.Cancel();
                    }
                }
            )
        );

        Assert.Equal(hashes + 1, calls);
        Assert.False(watch.HoldsAnything);
    }
}
