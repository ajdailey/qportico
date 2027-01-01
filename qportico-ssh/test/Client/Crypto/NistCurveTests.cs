using System.Numerics;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>
/// Our own check of a point. The systems refuse a wrong one too, each with another exception, so a
/// test through an import shows only what the one it runs on does.
/// </summary>
public sealed class NistCurveTests
{
    [Theory]
    [InlineData(256)]
    [InlineData(384)]
    [InlineData(521)]
    public void Decode_itself_refuses_a_point_off_the_curve(int bits)
    {
        var curve = Find(bits);
        var size = curve.FieldSize;
        using var key = ECDiffieHellman.Create(curve.Curve);
        var point = NistCurve.Encode(key.ExportParameters(false).Q);

        var decoded = curve.Decode(point);

        Assert.Equal(point, NistCurve.Encode(decoded.Q));
        byte[] x = point[1..(1 + size)];
        byte[] y = point[(1 + size)..];
        Refused([4, .. x, .. y[..^1], (byte)(y[^1] ^ 1)]);
        Refused([4, .. x[..^1], (byte)(x[^1] ^ 1), .. y]);
        Refused([4, .. y, .. x]);
        Refused([4, .. x, .. new byte[size]]);
        Refused([4, .. new byte[2 * size]]);
        Refused([4, .. Enumerable.Repeat((byte)0xFF, 2 * size)]);

        void Refused(byte[] wrong)
        {
            var failure = Assert.Throws<ProtocolException>(() => curve.Decode(wrong));
            Assert.Contains($"not on nistp{bits}", failure.Message);
            Assert.IsNotType<CryptographicException>(failure.InnerException, exactMatch: false);
        }
    }

    /// <summary>
    /// The same point with the prime added to a coordinate is a second encoding, which would give a
    /// key two fingerprints. Only this curve has room for it in every point.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_coordinate_must_be_below_the_prime(bool first)
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP521);
        var q = key.ExportParameters(false).Q;
        var prime = (BigInteger.One << 521) - 1;

        var x = first ? Add(q.X!) : q.X!;
        var y = first ? q.Y! : Add(q.Y!);

        Assert.Throws<ProtocolException>(() => NistCurve.P521.Decode([4, .. x, .. y]));

        byte[] Add(byte[] number)
        {
            var sum = new BigInteger(number, isUnsigned: true, isBigEndian: true) + prime;
            var bytes = sum.ToByteArray(isUnsigned: true, isBigEndian: true);
            return [.. new byte[number.Length - bytes.Length], .. bytes];
        }
    }

    private static NistCurve Find(int bits) =>
        bits switch
        {
            256 => NistCurve.P256,
            384 => NistCurve.P384,
            _ => NistCurve.P521,
        };
}
