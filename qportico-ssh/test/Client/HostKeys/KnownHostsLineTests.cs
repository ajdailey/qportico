using System.Text;
using QPortico.Ssh.Client.HostKeys;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The names, markers and keys of a known-hosts line.</summary>
public sealed class KnownHostsLineTests
{
    [Theory]
    [InlineData("river", "river", 22, true)]
    [InlineData("RIVER", "river", 22, true)]
    [InlineData("river", "RiVer", 22, true)]
    [InlineData("a,river,b", "river", 22, true)]
    [InlineData("a,,river", "river", 22, true)]
    [InlineData("river.example", "river", 22, false)]
    [InlineData("river", "river.example", 22, false)]
    [InlineData("river", "river", 2222, false)]
    [InlineData("[river]:2222", "river", 2222, true)]
    [InlineData("[river]:2222", "river", 22, false)]
    [InlineData("[river]:22", "river", 22, false)]
    [InlineData("[river]:2222", "river", 2223, false)]
    [InlineData("[fe80::1]:2222", "fe80::1", 2222, true)]
    [InlineData("fe80::1", "fe80::1", 22, true)]
    [InlineData("*.example", "river.example", 22, true)]
    [InlineData("*.example", "example", 22, false)]
    [InlineData("r?ver", "river", 22, true)]
    [InlineData("r?ver", "rver", 22, false)]
    [InlineData("river?", "river", 22, false)]
    [InlineData("*", "river", 22, true)]
    [InlineData("*", "river", 2222, true)]
    [InlineData("**r**r**", "river", 22, true)]
    [InlineData("*a*a*b", "aaaaab", 22, true)]
    [InlineData("*a*a*c", "aaaaab", 22, false)]
    [InlineData("[*]:2222", "river", 2222, true)]
    [InlineData("[*.example]:*", "river.example", 2222, true)]
    [InlineData("!river", "river", 22, false)]
    [InlineData("!river", "other", 22, false)]
    [InlineData("*,!river", "river", 22, false)]
    [InlineData("!river,*", "river", 22, false)]
    [InlineData("!river,*", "other", 22, true)]
    [InlineData("*,!r*", "river", 22, false)]
    [InlineData("\u212Aey", "key", 22, false)]
    [InlineData("key", "\u212Aey", 22, false)]
    [InlineData("t\u00FCr", "t\u00FCr", 22, true)]
    [InlineData("t\u00FCr", "t\u00DCr", 22, false)]
    public void Names_match_as_patterns(string names, string host, int port, bool matches)
    {
        var line = Read($"{names} {MockKeys.P256.Line}", new(host, port));

        Assert.Equal(matches, line is not null);
        Assert.Equal(matches, line?.Key!.Is(MockKeys.P256) == true);
    }

    [Theory]
    [InlineData("river", 22, "river", 22, true)]
    [InlineData("RIVER", 22, "river", 22, true)]
    [InlineData("river", 2222, "river", 2222, true)]
    [InlineData("river", 2222, "river", 22, false)]
    [InlineData("river", 22, "river", 2222, false)]
    [InlineData("other", 22, "river", 22, false)]
    public void A_hashed_name_matches_the_whole_name(
        string written,
        int writtenPort,
        string host,
        int port,
        bool matches
    )
    {
        var names = new KnownHostsName(written, writtenPort).Write(hashed: true);

        Assert.DoesNotContain(written, names, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(matches, Read($"{names} {MockKeys.P256.Line}", new(host, port)) is not null);
    }

    [Fact]
    public void Each_hashed_name_has_its_own_salt()
    {
        var name = new KnownHostsName("river", 22);

        Assert.NotEqual(name.Write(hashed: true), name.Write(hashed: true));
    }

    /// <summary>
    /// A revoked key is refused on every port, although the line names the host without one: a line that
    /// names a host is meant for the host.
    /// </summary>
    [Theory]
    [InlineData("@revoked river", true)]
    [InlineData("@revoked [river]:2222", true)]
    [InlineData("@revoked [river]:2223", false)]
    [InlineData("@revoked other", false)]
    [InlineData("river", false)]
    [InlineData("@cert-authority river", false)]
    public void Only_a_revocation_counts_without_the_port(string names, bool matches) =>
        Assert.Equal(
            matches,
            Read($"{names} {MockKeys.P256.Line}", new("river", 2222))
                is not (null or { Kind: LineKind.AuthorityElsewhere })
        );

    [Fact]
    public void A_hashed_revocation_counts_without_the_port()
    {
        var names = new KnownHostsName("river", 22).Write(hashed: true);

        var line = Read($"@revoked {names} {MockKeys.P256.Line}", new("river", 2222));

        Assert.Equal(LineKind.Revoked, line?.Kind);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("#river KEY", false)]
    [InlineData("  # river KEY", false)]
    [InlineData("  river \t KEY", true)]
    [InlineData("\triver\tKEY\tcomment more", true)]
    [InlineData("river KEY\r", true)]
    [InlineData("river KEY comment\r", true)]
    [InlineData("@unknown river KEY", false)]
    [InlineData("@ river KEY", false)]
    [InlineData("@CERT-AUTHORITY river KEY", false)]
    public void Fields_are_separated_by_blanks_and_tabs(string text, bool counts)
    {
        var line = Read(text.Replace("KEY", MockKeys.P256.Line, StringComparison.Ordinal));

        Assert.Equal(counts, line?.Key?.Is(MockKeys.P256) == true);
        Assert.Equal(counts, line is not null);
    }

    [Fact]
    public void Markers_give_the_kind()
    {
        Assert.Equal(LineKind.Key, Read($"river {MockKeys.P256.Line}")!.Kind);
        Assert.Equal(LineKind.Revoked, Read($"@revoked river {MockKeys.P256.Line}")!.Kind);
        Assert.Equal(LineKind.Authority, Read($"@cert-authority river {MockKeys.P256.Line}")!.Kind);
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("**", false)]
    [InlineData("*,*", false)]
    [InlineData("river", false)]
    public void Only_the_lone_star_is_every_host(string names, bool every) =>
        Assert.Equal(every, Read($"@cert-authority {names} {MockKeys.P256.Line}")!.EveryHost);

    public static TheoryData<string> DamagedKeys
    {
        get
        {
            var (type, base64) = (MockKeys.P256.Type, MockKeys.P256.Line.Split(' ')[1]);
            return
            [
                "",
                type,
                $"{type} ",
                $"{type} {base64[..^4]}",
                $"{type} {base64[..^1]}",
                $"{type} {base64[..8]}",
                $"{type} {base64}AAAA",
                $"{type} !{base64}",
                $"{type.ToUpperInvariant()} {base64}",
                $"ssh-ed25519 {base64}",
                $"{base64} {type}",
                MockKeys.Any("ssh-ed25519"),
                "ssh-ed25519 " + Convert.ToBase64String(Wired.Strings([])),
            ];
        }
    }

    [Theory]
    [MemberData(nameof(DamagedKeys))]
    public void A_damaged_key_is_no_key(string key)
    {
        Assert.Null(Read($"river {key}")!.Key);
        Assert.Null(Read($"@revoked river {key}")!.Key);
        Assert.Null(Read($"@revoked other {key}"));
    }

    /// <summary>Hosts are known by keys we do not use, too.</summary>
    [Theory]
    [InlineData("ssh-dss")]
    [InlineData("sk-ssh-ed25519@openssh.com")]
    [InlineData("future-type")]
    public void A_key_of_any_type_is_read(string type)
    {
        var key = Read($"river {MockKeys.Any(type, [1], [2], [3], [4])}")!.Key!;

        Assert.Equal(type, key.Type);
        Assert.StartsWith("SHA256:", key.Fingerprint, StringComparison.Ordinal);
        Assert.False(key.IsUsable(leastRsaBits: 1_024));
    }

    public static TheoryData<string> UnreadableNames =>
        [
            "|1|",
            "|1|AAAA|AAAA",
            "|2|AAAAAAAAAAAAAAAAAAAAAAAAAAA=|AAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            "|1|AAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            "|1|AAAAAAAAAAAAAAAAAAAAAAAAAAA=|AAAAAAAAAAAAAAAAAAAAAAAAAAA=x",
            "|1|AAAAAAAAAAAAAAAAAAAAAAAAAAAA|AAAAAAAAAAAAAAAAAAAAAAAAAAA=",
        ];

    /// <summary>A revocation that cannot be read can mean this host, so it does not go unnoticed.</summary>
    [Theory]
    [MemberData(nameof(UnreadableNames))]
    public void Unreadable_names_count_only_when_they_revoke(string names)
    {
        Assert.Null(Read($"{names} {MockKeys.P256.Line}"));
        Assert.Null(Read($"@cert-authority {names} {MockKeys.P256.Line}"));
        Assert.Equal(
            new KnownHostsLine(LineKind.Revoked, null, EveryHost: false),
            Read($"@revoked {names} {MockKeys.P256.Line}")
        );
    }

    [Fact]
    public void A_revocation_without_names_counts() =>
        Assert.Equal(LineKind.Revoked, Read("@revoked")!.Kind);

    /// <summary>A host in such a line would otherwise count as a new one.</summary>
    [Fact]
    public void A_line_with_many_names_or_a_long_comment_is_read()
    {
        var names = string.Join(',', Enumerable.Repeat("a", 100_000));

        Assert.NotNull(Read($"{names},river {MockKeys.P256.Line}")!.Key);
        Assert.NotNull(Read($"river {MockKeys.P256.Line} {new string('c', 200_000)}")!.Key);
    }

    /// <summary>A write that ends between two values leaves a key that looks whole.</summary>
    [Fact]
    public void A_key_cut_anywhere_is_not_whole()
    {
        string[] keys =
        [
            MockKeys.Rsa(2_048),
            MockKeys.P256.Line,
            MockKeys.Any("ssh-dss", [1], [2], [3], [4]),
        ];
        foreach (var key in keys.Select(each => each.Split(' ')))
        {
            Assert.NotNull(Read($"river {key[0]} {key[1]}")!.Key);
            for (var cut = 0; cut < key[1].Length; cut += 4)
            {
                Assert.Null(Read($"river {key[0]} {key[1][..cut]}")!.Key);
            }
        }
    }

    [Theory]
    [InlineData("river", 22, true)]
    [InlineData("fe80::1%eth0", 22, true)]
    [InlineData("t\u00FCr.example", 22, true)]
    [InlineData("", 22, false)]
    [InlineData("a b", 22, false)]
    [InlineData("a\u00A0b", 22, false)]
    [InlineData("a\tb", 22, false)]
    [InlineData("a\nb", 22, false)]
    [InlineData("a\rb", 22, false)]
    [InlineData("a\0b", 22, false)]
    [InlineData("a,b", 22, false)]
    [InlineData("#a", 22, false)]
    [InlineData("@revoked", 22, false)]
    [InlineData("|1|a", 22, false)]
    [InlineData("a*", 22, false)]
    [InlineData("a?", 22, false)]
    [InlineData("!a", 22, false)]
    [InlineData("[a]:2222", 22, false)]
    [InlineData("a\u202Eb", 22, false)]
    [InlineData("a\u200Bb", 22, false)]
    [InlineData("a\uD800b", 22, false)]
    [InlineData("a*", 2222, false)]
    public void Only_a_plain_name_can_be_written(string host, int port, bool allowed) =>
        Assert.Equal(allowed, new KnownHostsName(host, port).CanBeWritten);

    [Fact]
    public void A_written_name_is_in_lower_case_with_its_port()
    {
        Assert.Equal("river", new KnownHostsName("RiVer", 22).Write(hashed: false));
        Assert.Equal("[river]:2222", new KnownHostsName("RiVer", 2222).Write(hashed: false));
    }

    [Fact]
    public void A_name_is_cleaned_for_the_log() =>
        Assert.Equal("[a_b]:2222", new KnownHostsName("a\nb", 2222).ToString());

    /// <summary>Damage gives a line or none, never an exception, and no large reservation.</summary>
    [Fact]
    public void Random_damage_is_survived()
    {
        var name = new KnownHostsName("river", 2222);
        var mutator = new Mutator(
            Mutator.Seed,
            [
                Encoding.UTF8.GetBytes($"@revoked *,!a,river {MockKeys.P256.Line} comment"),
                Encoding.UTF8.GetBytes($"{name.Write(hashed: true)} {MockKeys.Rsa(2_048)}"),
                Encoding.UTF8.GetBytes($"@cert-authority [river]:2222\t{MockKeys.P384.Line}\r"),
            ]
        );
        KnownLine.Read(mutator.Next(), name);
        for (var i = 0; i < Mutator.Cases; i++)
        {
            var bytes = mutator.Next();
            var before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                KnownLine.Read(bytes, name)?.Key?.IsUsable(1_024);
            }
            catch (Exception e)
            {
                Assert.Fail($"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}");
            }
            var used = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(
                used < 1_024 * 1_024,
                $"Case {i} of seed {Mutator.Seed} took {used} bytes."
            );
        }
    }

    private static KnownHostsLine? Read(string line, KnownHostsName? name = null) =>
        KnownLine.Read(Encoding.UTF8.GetBytes(line), name ?? new KnownHostsName("river", 22));
}
