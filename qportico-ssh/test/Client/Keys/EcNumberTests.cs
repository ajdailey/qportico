using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// The private number of an EC key in another length than its curve has. LibreSSL, and so the
/// <c>ssh-keygen</c> of macOS, drops the zeros it starts with.
/// </summary>
public sealed class EcNumberTests : IDisposable
{
    private static readonly string[] _formats =
    [
        "sec1",
        "pkcs8",
        "sec1 encrypted",
        "pkcs8 encrypted",
    ];

    private readonly TemporaryFolder _folder = new();

    public static TheoryData<string, string, bool> Files
    {
        get
        {
            var files = new TheoryData<string, string, bool>();
            foreach (var curve in (string[])["nistP256", "nistP384", "nistP521"])
            {
                foreach (var format in _formats)
                {
                    files.Add(curve, format, false);
                    files.Add(curve, format, true);
                }
            }
            return files;
        }
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Zeros_in_front_can_be_missing(string curve, string format, bool isExplicit)
    {
        foreach (var zeros in (int[])[0, 1, 5])
        {
            var number = EcFiles.Number(curve, zeros);

            await AssertReadAsync(curve, number, number[zeros..], format, isExplicit);
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task More_zeros_in_front_do_not_matter(
        string curve,
        string format,
        bool isExplicit
    )
    {
        var number = EcFiles.Number(curve, 1);

        await AssertReadAsync(curve, number, number, format, isExplicit);
        await AssertReadAsync(curve, number, [0, 0, 0, .. number], format, isExplicit);
    }

    /// <summary>Damage in the older encrypted format shows as a wrong passphrase.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public async Task A_number_that_is_too_long_is_damage(
        string curve,
        string format,
        bool isExplicit
    )
    {
        var number = EcFiles.Number(curve, 1);
        byte[] tooLong = [1, .. number];
        var text = EcFiles.Write(curve, tooLong, EcFiles.Point(curve, number), format, isExplicit);

        var e = await Record.ExceptionAsync(() => ReadAsync(text));

        Assert.IsType(
            format == "sec1 encrypted"
                ? typeof(WrongPassphraseException)
                : typeof(InvalidDataException),
            e
        );
    }

    /// <summary>No system may decide this alone: a signature by such a key could give it away.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_point_of_another_key_is_damage(
        string curve,
        string format,
        bool isExplicit
    )
    {
        var other = EcFiles.Point(curve, EcFiles.Number(curve, 0));
        var text = EcFiles.Write(curve, EcFiles.Number(curve, 1), other, format, isExplicit);

        var e = await Record.ExceptionAsync(() => ReadAsync(text));

        Assert.IsType(
            format == "sec1 encrypted"
                ? typeof(WrongPassphraseException)
                : typeof(InvalidDataException),
            e
        );
    }

    /// <summary>The point is optional in the file; it follows from the private number.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_public_point_can_be_missing(string curve, string format, bool isExplicit)
    {
        var number = EcFiles.Number(curve, 1);

        await AssertReadAsync(curve, number, number[1..], format, isExplicit, withPoint: false);
    }

    private async Task AssertReadAsync(
        string curve,
        byte[] number,
        byte[] spelled,
        string format,
        bool isExplicit,
        bool withPoint = true
    )
    {
        var point = EcFiles.Point(curve, number);
        var text = EcFiles.Write(curve, spelled, withPoint ? point : null, format, isExplicit);

        using var key = await ReadAsync(text);

        Assert.Equal(point, key.PublicKey.Blob[^point.Length..]);
        Assert.True(KeyFiles.Signs(key));
    }

    private async Task<PrivateKey> ReadAsync(string file)
    {
        using var text = await KeyFiles.ReadTextAsync(_folder, file);
        return KeyFiles.Read(text, PemFiles.Passphrase);
    }
}
