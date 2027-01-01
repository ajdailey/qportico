using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.HostKeys;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>
/// The rows of the decision, each alone and each against the ones below it, in one file and in two.
/// </summary>
public sealed class HostKeyVerdictTests
{
    private static readonly SshTarget _target = new("river", "someone") { KnownHosts = [] };

    /// <summary>The key that is shown is P256.</summary>
    private static readonly string _good = $"river {MockKeys.P256.Line}";
    private static readonly string _revoked = $"@revoked * {MockKeys.P256.Line}";
    private static readonly string _damaged = "@revoked river ssh-ed25519 AAAA";
    private static readonly string _changed = $"river {MockKeys.OtherP256.Line}";
    private static readonly string _otherType = $"river {MockKeys.P384.Line}";
    private static readonly string _authority = $"@cert-authority *er {MockKeys.P384.Line}";
    private static readonly string _everyAuthority = $"@cert-authority * {MockKeys.P384.Line}";

    /// <summary>In the order of their weight.</summary>
    private static readonly (string Line, string State)[] _rows =
    [
        (_revoked, "Revoked"),
        (_damaged, "PerhapsRevoked"),
        (_good, "Known"),
        (_changed, "Changed"),
        (_otherType, "Unexpected"),
        (_authority, "Unexpected"),
        (_everyAuthority, "New"),
    ];

    public static TheoryData<int, int> Pairs
    {
        get
        {
            var pairs = new TheoryData<int, int>();
            for (var first = 0; first < _rows.Length; first++)
            {
                for (var second = first; second < _rows.Length; second++)
                {
                    pairs.Add(first, second);
                }
            }
            return pairs;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void The_upper_row_wins_in_any_order_and_any_file(int upper, int lower)
    {
        var (first, state) = _rows[upper];
        var second = _rows[lower].Line;

        Assert.Equal(state, Judge([first, second]).State.ToString());
        Assert.Equal(state, Judge([second, first]).State.ToString());
        Assert.Equal(state, Judge([first], [second]).State.ToString());
        Assert.Equal(state, Judge([second], [first]).State.ToString());
        Assert.Equal(state, Judge([], [], [second, "# none", first]).State.ToString());
    }

    [Fact]
    public void An_unknown_host_is_new()
    {
        var verdict = Judge([], [$"other {MockKeys.P256.Line}"]);

        Assert.Equal(HostKeyState.New, verdict.State);
        Assert.Equal(Key("ecdsa-sha2-nistp256", MockKeys.P256.Fingerprint), verdict.Warning.Shown);
        Assert.Empty(verdict.Warning.Known);
        Assert.Null(verdict.Warning.Certificate);
    }

    /// <summary>A revoked other key says nothing about the host's present one.</summary>
    [Theory]
    [InlineData("@revoked")]
    [InlineData("@cert-authority")]
    public void A_marked_key_never_makes_a_host_known(string marker)
    {
        Assert.NotEqual(HostKeyState.Known, Judge([$"{marker} river {MockKeys.P256.Line}"]).State);
        Assert.NotEqual(
            HostKeyState.Changed,
            Judge([$"{marker} river {MockKeys.OtherP256.Line}"]).State
        );
    }

    [Fact]
    public void The_known_keys_are_named_each_once()
    {
        var verdict = Judge(
            [_otherType, _authority],
            [_otherType, $"river {MockKeys.Any("ssh-dss", [1], [2], [3], [4])}"]
        );

        Assert.Equal(["ecdsa-sha2-nistp384", "ssh-dss"], verdict.Warning.Known.Select(k => k.Type));
        Assert.Equal(MockKeys.P384.Fingerprint, verdict.Warning.Known[0].Fingerprint);
        Assert.Equal(SshCertificateProblem.Missing, verdict.Warning.Certificate);
        Assert.Null(Judge([_otherType, _everyAuthority]).Warning.Certificate);
        Assert.Empty(Judge([_authority]).Warning.Known);
    }

    [Fact]
    public void The_list_of_known_keys_is_bounded()
    {
        var lines = Enumerable
            .Range(0, 100)
            .Select(i => $"river {MockKeys.Any("ssh-dss", [(byte)i], [2], [3], [4])}")
            .ToArray();

        Assert.Equal(HostKeyVerdict.MostKnown, Judge(lines).Warning.Known.Count);
    }

    [Fact]
    public void A_damaged_revocation_names_its_place()
    {
        var verdict = Judge([_good], ["# none", "", _damaged]);

        Assert.Equal(("1", 3), (verdict.Path, verdict.Line));
    }

    /// <summary>The host is not a new one, although its key is lost.</summary>
    [Theory]
    [InlineData("river ssh-ed25519 AAAA", true)]
    [InlineData("*.example,riv* damaged", true)]
    [InlineData("* ssh-ed25519 AAAA", false)]
    [InlineData("other ssh-ed25519 AAAA", false)]
    public void A_line_that_names_the_host_counts_without_its_key(string line, bool counts)
    {
        var verdict = Judge([line]);

        Assert.Equal(counts ? HostKeyState.Unexpected : HostKeyState.New, verdict.State);
        Assert.Equal(counts, verdict.Warning.HasUnreadable);
        Assert.Empty(verdict.Warning.Known);
        // Another line that has the key settles it.
        Assert.Equal(HostKeyState.Known, Judge([line, _good]).State);
    }

    /// <summary>An answer to the plain question is none to the strong one.</summary>
    [Fact]
    public void An_unreadable_key_that_appears_raises_another_question()
    {
        var plain = Judge([_otherType]);

        Assert.False(Judge([_otherType, "river ssh-ed25519 AAAA"]).AsksAs(plain));
    }

    [Fact]
    public void A_cancel_ends_the_comparison()
    {
        using var cancel = new CancellationTokenSource();
        var line = KnownLine.Read(
            Encoding.UTF8.GetBytes(_otherType),
            new KnownHostsName("river", 22)
        )!;
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            HostKeyVerdict.Judge(
                MockKeys.P256,
                null,
                new SshTarget("river", "someone") { KnownHosts = [] },
                [new KnownHostsContent("1", [line], HasHashed: false)],
                cancel.Token
            )
        );
    }

    [Fact]
    public void An_answer_counts_only_for_the_same_question()
    {
        var other = Judge([_otherType]);

        Assert.True(other.AsksAs(Judge([_otherType, _otherType])));
        Assert.True(Judge([]).AsksAs(Judge([])));
        Assert.False(other.AsksAs(null));
        Assert.False(other.AsksAs(Judge([])));
        Assert.False(other.AsksAs(Judge([_otherType, _authority])));
        Assert.False(Judge([]).AsksAs(Judge([_everyAuthority])));
        Assert.False(other.AsksAs(Judge([_otherType, $"river {MockKeys.P521.Line}"])));
        Assert.False(Judge([_good]).AsksAs(Judge([_good])));
        Assert.False(Judge([_changed]).AsksAs(Judge([_changed])));
    }

    /// <summary>Judges <see cref="MockKeys.P256"/>; each file has its place in the list as its path.</summary>
    private static HostKeyVerdict Judge(params string[][] files)
    {
        var name = new KnownHostsName(_target.Host, _target.Port);
        return HostKeyVerdict.Judge(
            MockKeys.P256,
            null,
            _target,
            [
                .. files.Select(
                    (lines, i) =>
                        new KnownHostsContent(
                            $"{i}",
                            [
                                .. lines
                                    .Select(
                                        (line, at) =>
                                            KnownLine.Read(Encoding.UTF8.GetBytes(line), name)
                                                is { } read
                                                ? read with
                                                {
                                                    Number = at + 1,
                                                }
                                                : null
                                    )
                                    .OfType<KnownHostsLine>(),
                            ],
                            HasHashed: false
                        )
                ),
            ],
            CancellationToken.None
        );
    }

    private static SshHostKey Key(string type, string fingerprint) =>
        new(_target.Host, _target.Port, type, fingerprint);
}
