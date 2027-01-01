using System.Security.Cryptography;
using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>Host keys made for the tests.</summary>
internal static class MockKeys
{
    internal static PublicKey P256 { get; } = Create("nistp256", ECCurve.NamedCurves.nistP256);

    /// <summary>Another key of the type of <see cref="P256"/>.</summary>
    internal static PublicKey OtherP256 { get; } = Create("nistp256", ECCurve.NamedCurves.nistP256);

    internal static PublicKey P384 { get; } = Create("nistp384", ECCurve.NamedCurves.nistP384);

    internal static PublicKey P521 { get; } = Create("nistp521", ECCurve.NamedCurves.nistP521);

    /// <summary>The two fields of a key of any type, which only the file format checks.</summary>
    internal static string Any(string type, params byte[][] values) =>
        type
        + " "
        + Convert.ToBase64String(Wired.Strings([Encoding.ASCII.GetBytes(type), .. values]));

    /// <summary>The two fields of an RSA key of that many bits.</summary>
    internal static string Rsa(int bits)
    {
        var modulus = new byte[bits / 8];
        modulus[0] = 0x80;
        modulus[^1] = 1;
        return "ssh-rsa " + Convert.ToBase64String(KeyBlobs.Rsa([1, 0, 1], modulus));
    }

    private static PublicKey Create(string name, ECCurve curve)
    {
        using var key = ECDsa.Create(curve);
        var point = key.ExportParameters(includePrivateParameters: false).Q;
        return PublicKey.Parse(
            KeyBlobs.Ecdsa(name, [4, .. point.X!, .. point.Y!]),
            PublicKey.LeastRsaBits
        );
    }
}
