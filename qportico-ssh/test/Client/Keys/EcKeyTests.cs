using System.Formats.Asn1;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>What an EC key says twice: its public point, and its curve inside PKCS #8.</summary>
public sealed class EcKeyTests
{
    private const string _p256 = "1.2.840.10045.3.1.7";
    private const string _p384 = "1.3.132.0.34";

    /// <summary>Enough keys to have both kinds of y.</summary>
    [Fact]
    public void A_compressed_point_has_to_be_that_of_the_key()
    {
        var kinds = new HashSet<byte>();
        for (byte number = 1; number <= 8; number++)
        {
            using var key = EcKey.Read(Sec1(number, _p256, point: null), outer: null);
            var whole = key.PublicKey.Blob[^65..].ToArray();
            var kind = (byte)(2 + (whole[^1] & 1));
            kinds.Add(kind);

            using var same = EcKey.Read(Sec1(number, _p256, [kind, .. whole[1..33]]), outer: null);

            Assert.Equal(key.PublicKey.Blob, same.PublicKey.Blob);
            foreach (
                var other in (byte[][])
                    [
                        [(byte)(kind ^ 1), .. whole[1..33]],
                        [kind, .. whole[33..]],
                        [4, .. whole[1..33]],
                        [],
                    ]
            )
            {
                Assert.Throws<InvalidDataException>(() =>
                    EcKey.Read(Sec1(number, _p256, other), outer: null)
                );
            }
        }
        Assert.Equal(2, kinds.Count);
    }

    /// <summary>X9.62: the first byte is 6 or 7, by the lowest bit of y, and both numbers follow.</summary>
    [Fact]
    public void A_hybrid_point_has_to_be_that_of_the_key()
    {
        var kinds = new HashSet<byte>();
        for (byte number = 1; number <= 8; number++)
        {
            using var key = EcKey.Read(Sec1(number, _p256, point: null), outer: null);
            var whole = key.PublicKey.Blob[^65..].ToArray();
            var kind = (byte)(6 + (whole[^1] & 1));
            kinds.Add(kind);

            using var same = EcKey.Read(Sec1(number, _p256, [kind, .. whole[1..]]), outer: null);

            Assert.Equal(key.PublicKey.Blob, same.PublicKey.Blob);
            var otherX = whole[1..];
            otherX[0] ^= 1;
            var otherY = whole[1..];
            otherY[32] ^= 1;
            foreach (
                var other in (byte[][])
                    [
                        [(byte)(kind ^ 1), .. whole[1..]],
                        [kind, .. otherX],
                        [kind, .. otherY],
                        [kind, .. whole[1..33]],
                    ]
            )
            {
                Assert.Throws<InvalidDataException>(() =>
                    EcKey.Read(Sec1(number, _p256, other), outer: null)
                );
            }
        }
        Assert.Equal(2, kinds.Count);
    }

    [Theory]
    [InlineData(_p256, true)]
    [InlineData(null, true)]
    [InlineData(_p384, false)]
    public void The_curve_inside_PKCS8_has_to_be_the_one_outside(string? inside, bool isRead)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(0);
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.2.840.10045.2.1");
                writer.WriteObjectIdentifier(_p256);
            }
            writer.WriteOctetString(Sec1(5, inside, point: null));
        }

        var e = Record.Exception(() => EcKey.ReadPkcs8(writer.Encode()).Dispose());

        Assert.Equal(isRead ? null : typeof(InvalidDataException), e?.GetType());
    }

    [Fact]
    public void A_key_alone_has_to_name_its_curve() =>
        Assert.Throws<InvalidDataException>(() => EcKey.Read(Sec1(5, null, null), outer: null));

    /// <summary>RFC 8018 Sec 6.1.1: 1 to 8 bytes, or 1 to 16, each with their number.</summary>
    [Theory]
    [InlineData("0000000000000001", 8, 7)]
    [InlineData("0808080808080808", 8, 0)]
    [InlineData("00000000000000000808080808080808", 8, 8)]
    [InlineData("10101010101010101010101010101010", 16, 0)]
    [InlineData("0000000000000000", 8, null)]
    [InlineData("0000000000000102", 8, null)]
    [InlineData("0008080808080808", 8, null)]
    [InlineData("09090909090909090909090909090909", 8, null)]
    [InlineData("11111111111111111111111111111111", 16, null)]
    [InlineData("", 8, null)]
    public void Padding_is_whole_or_the_passphrase_is_wrong(
        string data,
        int block,
        int? expected
    ) =>
        Assert.Equal(
            expected,
            CbcDecryption.LengthWithoutPadding(Convert.FromHexString(data), block)
        );

    private static byte[] Sec1(byte number, string? curve, byte[]? point)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(1);
            writer.WriteOctetString([number]);
            if (curve is not null)
            {
                using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
                {
                    writer.WriteObjectIdentifier(curve);
                }
            }
            if (point is not null)
            {
                using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1)))
                {
                    writer.WriteBitString(point);
                }
            }
        }
        return writer.Encode();
    }
}
