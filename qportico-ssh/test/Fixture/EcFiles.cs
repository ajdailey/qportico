using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Paddings;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// Makes files of EC keys with a chosen, visibly mock private number, spelled as the test wants.
/// A new key from a program has a number with zeros in front only by chance.
/// </summary>
internal static class EcFiles
{
    private static readonly Asn1Tag _curveTag = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag _pointTag = new(TagClass.ContextSpecific, 1);

    /// <summary>Returns a private number in the full length of its curve.</summary>
    /// <param name="curve">For example <c>nistP256</c>.</param>
    /// <param name="zeros">The zero bytes it starts with.</param>
    internal static byte[] Number(string curve, int zeros)
    {
        var number = new byte[(Curve(curve).N.BitLength + 7) / 8];
        number.AsSpan(zeros).Fill(0x11);
        if (zeros == 0)
        {
            // The first byte of a P-521 number is 0 or 1.
            number[0] = 1;
        }
        return number;
    }

    /// <summary>Returns the public point of a private number: 4, X and Y.</summary>
    internal static byte[] Point(string curve, ReadOnlySpan<byte> number) =>
        Curve(curve)
            .G.Multiply(new Org.BouncyCastle.Math.BigInteger(1, number.ToArray()))
            .Normalize()
            .GetEncoded(compressed: false);

    /// <summary>Returns a key as the parameters .NET takes.</summary>
    internal static ECParameters Key(string curve, byte[] number)
    {
        var point = Point(curve, number).AsSpan(1);
        return new ECParameters
        {
            Curve = ECCurve.CreateFromFriendlyName(curve),
            D = number,
            Q = new ECPoint
            {
                X = point[..number.Length].ToArray(),
                Y = point[number.Length..].ToArray(),
            },
        };
    }

    /// <summary>Returns the text of a key file.</summary>
    /// <param name="curve">For example <c>nistP256</c>.</param>
    /// <param name="number">The private number, written as it is.</param>
    /// <param name="point">The public point; null leaves it out.</param>
    /// <param name="format"><c>sec1</c> or <c>pkcs8</c>, with <c>encrypted</c> after a space.</param>
    /// <param name="isExplicit">True to write the numbers of the curve in place of its name.</param>
    internal static string Write(
        string curve,
        byte[] number,
        byte[]? point,
        string format,
        bool isExplicit
    )
    {
        var numbers = Curve(curve);
        var name = isExplicit
            ? new X9ECParameters(
                numbers.Curve,
                new X9ECPoint(numbers.G, compressed: false),
                numbers.N,
                numbers.H,
                numbers.GetSeed()
            ).GetDerEncoded()
            : SecNamedCurves.GetOid(SecName(curve)).GetDerEncoded();
        var isPkcs8 = format.StartsWith("pkcs8", StringComparison.Ordinal);
        // OpenSSL names the curve once: in PKCS #8 it stands outside the inner key.
        var data = Sec1(number, point, isPkcs8 ? null : name);
        if (isPkcs8)
        {
            data = Pkcs8(data, name);
        }
        return format switch
        {
            "sec1" => PemEncoding.WriteString("EC PRIVATE KEY", data),
            "pkcs8" => PemEncoding.WriteString("PRIVATE KEY", data),
            "sec1 encrypted" => WriteLegacy(data),
            _ => PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", PemFiles.Encrypt(data)),
        };
    }

    private static X9ECParameters Curve(string curve) => SecNamedCurves.GetByName(SecName(curve));

    private static string SecName(string curve) => $"secp{curve[^3..]}r1";

    private static byte[] Sec1(byte[] number, byte[]? point, byte[]? curve)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(1);
            writer.WriteOctetString(number);
            if (curve is not null)
            {
                using (writer.PushSequence(_curveTag))
                {
                    writer.WriteEncodedValue(curve);
                }
            }
            if (point is not null)
            {
                using (writer.PushSequence(_pointTag))
                {
                    writer.WriteBitString(point);
                }
            }
        }
        return writer.Encode();
    }

    private static byte[] Pkcs8(byte[] key, byte[] curve)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(0);
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.2.840.10045.2.1");
                writer.WriteEncodedValue(curve);
            }
            writer.WriteOctetString(key);
        }
        return writer.Encode();
    }

    /// <summary>Encrypts with OpenSSL's own format, whose first 8 bytes of the IV are the salt.</summary>
    private static string WriteLegacy(byte[] data)
    {
        byte[] iv = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        var secret = new OpenSslPbeParametersGenerator();
        secret.Init(Encoding.UTF8.GetBytes(PemFiles.Passphrase), iv[..8]);
        var cipher = new PaddedBufferedBlockCipher(new CbcBlockCipher(new AesEngine()));
        cipher.Init(
            true,
            new Org.BouncyCastle.Crypto.Parameters.ParametersWithIV(
                secret.GenerateDerivedParameters("AES256", 256),
                iv
            )
        );
        var text = Convert.ToBase64String(
            cipher.DoFinal(data),
            Base64FormattingOptions.InsertLineBreaks
        );
        return "-----BEGIN EC PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\n"
            + $"DEK-Info: AES-256-CBC,{Convert.ToHexString(iv)}\n\n"
            + text.ReplaceLineEndings("\n")
            + "\n-----END EC PRIVATE KEY-----\n";
    }
}
