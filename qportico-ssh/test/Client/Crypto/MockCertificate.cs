using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>
/// Builds a certificate field by field, so that a test can get any of them wrong. As it stands it is a valid
/// one for the host <c>river</c>.
/// </summary>
/// <param name="Key">The certified key, in its own encoding.</param>
/// <param name="Authority">Signs.</param>
internal sealed record MockCertificate(byte[] Key, TestKey Authority)
{
    /// <summary>The name in front; null for the one that fits the key.</summary>
    internal string? Type { get; init; }

    internal byte[] Nonce { get; init; } = new byte[32];

    internal ulong Serial { get; init; } = 7;

    internal uint Role { get; init; } = (uint)CertificateRole.Host;

    internal byte[] Id { get; init; } = "mock id"u8.ToArray();

    internal byte[][] Principals { get; init; } = ["river"u8.ToArray()];

    internal ulong After { get; init; }

    internal ulong Before { get; init; } = ulong.MaxValue;

    /// <summary>Names and values in turn.</summary>
    internal string[] Options { get; init; } = [];

    internal string[] Extensions { get; init; } = [];

    /// <summary>The authority's key as shown; null for the true one.</summary>
    internal byte[]? AuthorityKey { get; init; }

    internal string Algorithm { get; init; } = "ecdsa-sha2-nistp256";

    /// <summary>Changes what is signed and sent.</summary>
    internal Func<byte[], byte[]> ChangeSigned { get; init; } = signed => signed;

    /// <summary>Changes the signature.</summary>
    internal Func<byte[], byte[]> ChangeSignature { get; init; } = signature => signature;

    /// <summary>A certificate for a key of the test.</summary>
    internal MockCertificate(TestKey key, TestKey authority)
        : this(key.Blob, authority) { }

    internal byte[] Build()
    {
        var length = (Key[2] << 8) | Key[3];
        var type = Type ?? Certificate.NameFor(Encoding.ASCII.GetString(Key, 4, length));
        var signed = ChangeSigned(
            Wired.Bytes(
                (ref writer) =>
                {
                    writer.Text(type);
                    writer.String(Nonce);
                    writer.Bytes(Key.AsSpan(4 + length));
                    writer.Bytes(BigEndian(Serial));
                    writer.UInt32(Role);
                    writer.String(Id);
                    writer.String(Wired.Strings(Principals));
                    writer.Bytes(BigEndian(After));
                    writer.Bytes(BigEndian(Before));
                    writer.String(Texts(Options));
                    writer.String(Texts(Extensions));
                    writer.String([]);
                    writer.String(AuthorityKey ?? Authority.Blob);
                }
            )
        );
        return [.. signed, .. Wired.Strings(ChangeSignature(Authority.Sign(Algorithm, signed)))];
    }

    internal Certificate Parse() => Certificate.Parse(Build());

    /// <summary>The line of a <c>-cert.pub</c> file.</summary>
    internal string Line()
    {
        var blob = Build();
        return $"{Encoding.ASCII.GetString(blob, 4, blob[3])} {Convert.ToBase64String(blob)} comment\n";
    }

    private static byte[] Texts(string[] texts) =>
        Wired.Strings([.. texts.Select(Encoding.Latin1.GetBytes)]);

    private static byte[] BigEndian(ulong value)
    {
        var bytes = new byte[sizeof(ulong)];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        return bytes;
    }
}
