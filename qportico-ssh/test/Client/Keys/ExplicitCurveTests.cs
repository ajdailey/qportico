using System.Formats.Asn1;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Key files with the numbers of their curve in place of its name. OpenSSL wrote them with
/// <c>-param_enc explicit</c>.
/// </summary>
public sealed class ExplicitCurveTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("nistP256", "sec1")]
    [InlineData("nistP256", "pkcs8")]
    [InlineData("nistP256", "sec1-aes")]
    [InlineData("nistP256", "pkcs8-aes")]
    [InlineData("nistP384", "sec1")]
    [InlineData("nistP384", "pkcs8")]
    [InlineData("nistP521", "sec1")]
    [InlineData("nistP521", "pkcs8")]
    public async Task A_file_is_read_as_if_it_named_its_curve(string curve, string format)
    {
        using var text = await KeyFiles.ReadTextAsync(Data($"{curve}.{format}"));
        var publicKey = (await File.ReadAllTextAsync(Data(curve + ".pub"), CancellationToken.None))
            .Split(' ')[1]
            .Trim();

        using var key = KeyFiles.Read(text, "mock-passphrase");

        Assert.Equal(publicKey, Convert.ToBase64String(key.PublicKey.Blob.Span));
        Assert.True(KeyFiles.Signs(key));
    }

    [Fact]
    public async Task A_curve_SSH_does_not_use_is_refused()
    {
        using var text = await KeyFiles.ReadTextAsync(Data("secp256k1.sec1"));

        Assert.Throws<NotSupportedException>(() => KeyReader.Read(text));
    }

    /// <summary>
    /// The name of secp256k1. The platform must not see it, as some refuse it like damaged data.
    /// </summary>
    [Fact]
    public void A_name_SSH_does_not_use_is_refused_before_the_platform_reads_the_key()
    {
        var sec1 = Convert.FromHexString("300F020101040101A00706052B8104000A");
        var pkcs8 = Convert.FromHexString(
            "301F020100301006072A8648CE3D020106052B8104000A04083006020101040101"
        );

        Assert.Throws<NotSupportedException>(() => EcKey.Read(sec1, outer: null));
        Assert.Throws<NotSupportedException>(() => EcKey.ReadPkcs8(pkcs8));
    }

    /// <summary>One wrong number, such as another base point, makes it another curve.</summary>
    [Theory]
    [InlineData("nistP256")]
    [InlineData("nistP384")]
    [InlineData("nistP521")]
    public async Task Any_changed_bit_in_the_curve_is_refused(string curve)
    {
        var (data, start, length) = await ParametersAsync(curve);
        for (var bit = 0; bit < length * 8; bit++)
        {
            var changed = (byte[])data.Clone();
            changed[start + (bit / 8)] ^= (byte)(1 << (bit % 8));

            // Without a file: thousands of them take minutes on Windows.
            var e = Record.Exception(() => EcKey.Read(changed, outer: null));

            // PemKey reports the last two as damage.
            Assert.True(
                e is NotSupportedException or AsnContentException or CryptographicException,
                $"Bit {bit}: {e?.ToString() ?? "accepted"}"
            );
        }
    }

    /// <summary>Older programs drop the zeros a number starts with, and the seed is optional.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Another_spelling_of_the_same_curve_is_read(bool shortNumbers, bool noSeed)
    {
        var (data, _, _) = await ParametersAsync("nistP521");

        using var key = await ReadAsync(Respell(data, shortNumbers, noSeed));

        Assert.Contains(
            Convert.ToBase64String(key.PublicKey.Blob.Span),
            await File.ReadAllTextAsync(Data("nistP521.pub"), CancellationToken.None),
            StringComparison.Ordinal
        );
    }

    private static string Data(string name) => KeyFiles.Data("explicit", name);

    private async Task<PrivateKey> ReadAsync(byte[] data)
    {
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString("EC PRIVATE KEY", data)
        );
        return KeyFiles.Read(text, "");
    }

    /// <summary>Returns a key and the place of its curve.</summary>
    private static async Task<(byte[] Data, int Start, int Length)> ParametersAsync(string curve)
    {
        using var text = await KeyFiles.ReadTextAsync(Data(curve + ".sec1"));
        using var secret = text.Decode();
        var data = secret.Span.ToArray();
        var key = new AsnReader(data, AsnEncodingRules.DER).ReadSequence();
        key.ReadInteger();
        key.ReadOctetString();
        var curveData = key.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0))
            .PeekEncodedValue();
        Assert.True(data.AsSpan().Overlaps(curveData.Span, out var start));
        return (data, start, curveData.Length);
    }

    private static byte[] Respell(byte[] data, bool shortNumbers, bool noSeed)
    {
        var tag = new Asn1Tag(TagClass.ContextSpecific, 0);
        var key = new AsnReader(data, AsnEncodingRules.DER).ReadSequence();
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
            using (writer.PushSequence(tag))
            using (writer.PushSequence())
            {
                var all = key.ReadSequence(tag).ReadSequence();
                writer.WriteEncodedValue(all.ReadEncodedValue().Span);
                writer.WriteEncodedValue(all.ReadEncodedValue().Span);
                var numbers = all.ReadSequence();
                using (writer.PushSequence())
                {
                    for (var i = 0; i < 2; i++)
                    {
                        var number = numbers.ReadOctetString();
                        writer.WriteOctetString(
                            shortNumbers ? number.AsSpan().TrimStart((byte)0) : number
                        );
                    }
                    if (!noSeed)
                    {
                        writer.WriteEncodedValue(numbers.ReadEncodedValue().Span);
                    }
                }
                while (all.HasData)
                {
                    writer.WriteEncodedValue(all.ReadEncodedValue().Span);
                }
            }
            writer.WriteEncodedValue(key.ReadEncodedValue().Span);
        }
        return writer.Encode();
    }
}
