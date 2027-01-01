using System.Text;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>A line that revokes a key says so for the key it means, or counts as damaged. It is never passed over.</summary>
public sealed class RevokedKeyTests
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";

    public static TheoryData<string> Damaged =>
        [
            "ed25519 short",
            "ed25519 not on the curve",
            "ecdsa short",
            "ecdsa not on the curve",
            "ecdsa other curve",
            "rsa without a modulus",
            "rsa even",
            "certificate",
            "certificate of whole values",
        ];

    [Theory]
    [MemberData(nameof(Damaged))]
    public void A_damaged_key_can_mean_every_host(string what)
    {
        using var key = TestKey.Ecdsa();
        var point = Values(key)[1];
        var blob = what switch
        {
            "ed25519 short" => KeyBlobs.Ed25519(new byte[31]),
            "ed25519 not on the curve" => KeyBlobs.Ed25519(NoPoint()),
            "ecdsa short" => Wired.Strings(Text(_ecdsa), Text("nistp256"), point[..64]),
            "ecdsa not on the curve" => Wired.Strings(
                Text(_ecdsa),
                Text("nistp256"),
                [.. point[..64], (byte)(point[64] ^ 1)]
            ),
            "ecdsa other curve" => Wired.Strings(Text(_ecdsa), Text("nistp257"), point),
            "rsa without a modulus" => Wired.Strings(Text("ssh-rsa"), [3], [0, 0]),
            "rsa even" => Wired.Strings(
                Text("ssh-rsa"),
                [3],
                [.. new byte[] { 1 }, .. new byte[256]]
            ),
            // What is behind the key can look like further values. Whether it does depends on the serial number.
            "certificate of whole values" => Wired.Strings(
                Text($"{_ecdsa}-cert-v01@openssh.com"),
                new byte[32],
                Text("nistp256"),
                point
            ),
            _ => new MockCertificate(key, key).Build(),
        };

        var line = Read(blob);

        Assert.Equal((LineKind.Revoked, null), (line.Kind, line.Key));
    }

    /// <summary>Another program can write the numbers with a zero too many or too few.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(3, 3)]
    [InlineData(0, -1)]
    public void The_numbers_of_an_RSA_key_count_by_their_value(int exponentZeros, int modulusZeros)
    {
        using var key = TestKey.Rsa();
        var values = Values(key);
        var modulus = modulusZeros < 0 ? values[1][1..] : [.. new byte[modulusZeros], .. values[1]];
        var blob = Wired.Strings(
            Text("ssh-rsa"),
            [.. new byte[exponentZeros], .. values[0]],
            modulus
        );

        Assert.True(Read(blob).Key!.Is(PublicKey.Parse(key.Blob)));
    }

    /// <summary>A key too short for us is revoked all the same: the setting for weak algorithms can allow it.</summary>
    [Fact]
    public void A_short_RSA_key_is_whole()
    {
        var line = KnownLine.Read(
            Text($"@revoked * {MockKeys.Rsa(1_024)}"),
            new KnownHostsName("river", 22)
        );

        Assert.NotNull(line!.Key);
    }

    /// <summary>One old DSA key in the file must not stop every login.</summary>
    [Fact]
    public void A_key_of_a_type_we_never_accept_stops_nobody()
    {
        var blob = Wired.Strings(Text("ssh-dss"), [1], [2], [3], [4]);

        Assert.Equal("ssh-dss", Read(blob).Key!.Type);
    }

    /// <summary><c>ssh</c> compares the values in every line, see <c>KnownHostsComparisonTests</c>.</summary>
    [Fact]
    public void Other_lines_compare_the_values_too()
    {
        using var key = TestKey.Rsa();
        var values = Values(key);
        var blob = Wired.Strings(Text("ssh-rsa"), values[0], [0, .. values[1]]);

        var line = KnownLine.Read(
            Text($"river ssh-rsa {Convert.ToBase64String(blob)}"),
            new KnownHostsName("river", 22)
        );

        Assert.True(line!.Key!.Is(PublicKey.Parse(key.Blob)));
    }

    /// <summary>It can be a typing error, so the user learns that the line does nothing.</summary>
    [Theory]
    [InlineData("ssh-mock", true)]
    [InlineData("ecdsa-sha2-nistp257", true)]
    [InlineData("ssh-dss", false)]
    [InlineData("sk-ssh-ed25519@openssh.com", false)]
    [InlineData("sk-ecdsa-sha2-nistp256@openssh.com", false)]
    public void A_revocation_of_an_unknown_type_is_a_problem(string type, bool isProblem)
    {
        var blob = Wired.Strings(Text(type), [1], [2], [3], [4]);
        var steps = 0L;

        var line = KnownHostsLine.Read(
            Text($"@revoked * {type} {Convert.ToBase64String(blob)}"),
            new KnownHostsName("river", 22),
            ref steps,
            out _,
            out var problem
        );

        Assert.Equal(isProblem, !line!.Key!.IsOfKnownType);
        Assert.Equal(isProblem ? LineProblem.UnknownKeyType : null, problem);
    }

    /// <summary>
    /// A marker in other letters still names its hosts. One that runs into the names can mean every host.
    /// </summary>
    [Theory]
    [InlineData("@REVOKED river KEY", true)]
    [InlineData("@Revoked * KEY", true)]
    [InlineData("@REVOKED lake KEY", false)]
    [InlineData("@revoked* KEY", true)]
    [InlineData("@revokedriver KEY", true)]
    [InlineData("@REVOKED,river KEY", true)]
    [InlineData("@revoked@cert-authority lake KEY", true)]
    [InlineData("@revoke river KEY", true)]
    [InlineData("@Revoke lake KEY", false)]
    [InlineData("@revoke* KEY", true)]
    [InlineData("@revokes lake KEY", true)]
    [InlineData("@revok river KEY", false, true)]
    [InlineData("@ revoked river KEY", false, true)]
    [InlineData("@cert-revoked river KEY", false, true)]
    public void A_misspelled_marker_is_a_damaged_revocation(
        string text,
        bool isDamaged,
        bool isUnknown = false
    )
    {
        var steps = 0L;
        var line = KnownHostsLine.Read(
            Text(text.Replace("KEY", MockKeys.P256.Line, StringComparison.Ordinal)),
            new KnownHostsName("river", 22),
            ref steps,
            out _,
            out var problem
        );

        Assert.Equal(isDamaged, line?.IsMisspelled == true);
        Assert.Equal(isUnknown ? LineProblem.UnknownMarker : null, problem);
        Assert.Equal(isDamaged, line is { Kind: LineKind.Revoked, Key: null });
        Assert.Equal(isDamaged, line is not null);
    }

    private static KnownHostsLine Read(byte[] blob)
    {
        var type = new WireReader(blob).ReadName();
        return KnownLine.Read(
            Text($"@revoked * {type} {Convert.ToBase64String(blob)}"),
            new KnownHostsName("river", 22)
        )!;
    }

    /// <summary>The two values behind the type.</summary>
    private static byte[][] Values(TestKey key)
    {
        var reader = new WireReader(key.Blob);
        reader.ReadName();
        var first = reader.ReadString().ToArray();
        return [first, reader.ReadString().ToArray()];
    }

    private static byte[] NoPoint()
    {
        var bytes = new byte[Ed25519.PublicKeySize];
        while (Ed25519.ValidatePublicKeyFull(bytes))
        {
            bytes[0]++;
        }
        return bytes;
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);
}
