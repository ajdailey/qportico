using QPortico.Core.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Tests.Ssh.Config;
using QPortico.Core.Util;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Ssh;

public sealed class UserNameMaskTests
{
    private static readonly string _folder = Path.GetDirectoryName(MockConfig.UserFile)!;

    /// <summary>The line of the file, then a text of the log and what shows. <c>~</c> is the folder of the file.</summary>
    [Theory]
    [InlineData("%r_key", "Read ~/ann_key", "Read ~/%r_key")]
    [InlineData(
        "%r_key",
        "~/ann_key-cert.pub and ~/ann_key.pub",
        "~/%r_key-cert.pub and ~/%r_key.pub"
    )]
    [InlineData("%r_key.pub", "Read ~/ann_key: no", "Read ~/%r_key: no")]
    [InlineData("%r", "Not '~/ann': annex ann", "Not '~/%r': annex ann")]
    [InlineData("%r/a/%r.x", "Not '~/ann/a/ann.x'", "Not '~/%r/a/%r.x'")]
    [InlineData("%r/a/%r.x", "No folder ~/ann or ~/ann/a", "No folder ~/%r or ~/%r/a")]
    [InlineData("%r%r", "Read ~/annann", "Read ~/%r%r")]
    [InlineData("a%rb", "Read ~/aannb, ~/aannc", "Read ~/a%rb, ~/aannc")]
    // A folder that is a link has another name.
    [InlineData("%r_key", "Read /other/ann_key", "Read /other/%r_key")]
    [InlineData("a/%r/b", "Read /other/ann/b.tmp", "Read /other/%r/b.tmp")]
    // Other files, and the same word elsewhere.
    [InlineData("%r", "Read ~/annex, ~/joann", "Read ~/annex, ~/joann")]
    [InlineData("%r", "Read /home/ann/x for ann", "Read /home/ann/x for ann")]
    [InlineData("%r_key", "Read ~/ann2_key, /annex_key", "Read ~/ann2_key, /annex_key")]
    // After a cut.
    [InlineData("%r_key", "Read ~/a...", "Read ~/%r...")]
    [InlineData("%r_key", "Read ~/ann...", "Read ~/%r...")]
    [InlineData("%rkey", "Read ~/annk...: no", "Read ~/%rk...: no")]
    public async Task The_path_shows_the_token(string file, string text, string shown)
    {
        var mask = await Read("ann", $"IdentityFile ~/.ssh/{file}");

        Assert.Equal(Full(shown), mask.Apply(Full(text)));
    }

    [Theory]
    [InlineData("IdentityFile")]
    [InlineData("CertificateFile")]
    [InlineData("UserKnownHostsFile")]
    [InlineData("GlobalKnownHostsFile")]
    [InlineData("RevokedHostKeys")]
    [InlineData("IdentityAgent")]
    public async Task Each_setting_with_a_path_counts(string keyword)
    {
        var mask = await Read("ann", $"{keyword} ~/mock-%r");

        Assert.Equal(
            Path.Combine(MockConfig.Home, "mock-%r"),
            mask.Apply(Path.Combine(MockConfig.Home, "mock-ann"))
        );
    }

    /// <summary>The name is hidden in a pattern, and in the names that a wildcard finds.</summary>
    [Theory]
    [InlineData("more_%r", "more_ann", "more_%r")]
    [InlineData("%r/a*", "ann/ab", "%r/ab")]
    [InlineData("%r*", "ann_b", "%r_b")]
    public async Task An_included_file_counts(string pattern, string file, string shown)
    {
        var files = MockConfig.With($"Include {pattern}");
        var path = Full("~/" + file);
        files.Texts[path] = "Port none";
        var mask = new UserNameMask();

        var e = await Assert.ThrowsAsync<ConfigException>(() =>
            files.ReadAsync(MockConfig.Query() with { User = "ann", LogMask = mask })
        );

        Assert.StartsWith(path, e.Message, StringComparison.Ordinal);
        Assert.StartsWith(
            Full("~/" + shown) + ", line 1",
            mask.Apply(e.Message),
            StringComparison.Ordinal
        );
    }

    /// <summary>A wildcard in front of the name, where the pattern is no start of the path.</summary>
    [Theory]
    [InlineData("a*_%r", "ab_ann", "ab_%r")]
    [InlineData("a*/%r/b*", "ab/ann/bc", "ab/%r/bc")]
    public async Task A_file_behind_a_wildcard_counts(string pattern, string file, string shown)
    {
        var path = Full("~/" + file);
        var mask = new UserNameMask();

        await HostConfig.ReadAsync(
            MockConfig.Query() with
            {
                User = "ann",
                LogMask = mask,
            },
            new OneInclude(pattern, path),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(Full("~/" + shown), mask.Apply(path));
    }

    /// <summary>The list of jump hosts can have a name too.</summary>
    [Fact]
    public async Task The_jump_hosts_show_as_their_token()
    {
        Assert.SkipUnless(
            OsTraits.Current.IsFileName("me:flagword@lake"),
            "No file name on this system"
        );
        var mask = await Read("ann", "ProxyJump me:flagword@lake", "IdentityFile ~/%j_key");

        Assert.Equal(
            $"{MockConfig.Home}/%j_key",
            mask.Apply($"{MockConfig.Home}/me:flagword@lake_key")
        );
    }

    /// <summary>A path that cannot be taken apart is hidden whole.</summary>
    [Fact]
    public async Task A_path_with_a_mark_of_its_own_is_hidden()
    {
        var mask = await Read("ann", "IdentityFile ~/\uE000%r");

        Assert.Equal(
            "Read ...",
            mask.Apply($"Read {MockConfig.Home}{Path.DirectorySeparatorChar}\uE000ann")
        );
    }

    [Theory]
    [InlineData("for me:flagword", "for ...")]
    [InlineData("for flagword!", "for ...!")]
    [InlineData("/x/me:flagword_key", "/x/..._key")]
    [InlineData("/x/me:flag...", "/x/...")]
    [InlineData("/x/m...: no", "/x/...: no")]
    [InlineData("me at river", "me at river")]
    public void A_name_that_can_have_a_password_is_hidden_everywhere(string text, string shown)
    {
        var mask = new UserNameMask();
        mask.AddUser("me:flagword");

        Assert.Equal(shown, mask.Apply(text));
    }

    /// <summary>At every length, and with characters that a cleaning changes.</summary>
    [Theory]
    [InlineData("me:flagword")]
    [InlineData("me:flag\u202eword")]
    public void No_cut_shows_a_part_of_it(string user)
    {
        var mask = new UserNameMask();
        mask.AddUser(user);
        for (var length = 0; length <= user.Length + 8; length++)
        {
            var shown = mask.Apply($"No /x/{HostText.Line($"/x/{user}_k", length)}: no");

            Assert.DoesNotContain("me:", shown, StringComparison.Ordinal);
            Assert.DoesNotContain("flag", shown, StringComparison.Ordinal);
            Assert.DoesNotContain("m...", shown, StringComparison.Ordinal);
            Assert.DoesNotContain("me...", shown, StringComparison.Ordinal);
        }
        Assert.Equal("...", mask.Apply(HostText.Clean(user, new(100))));
    }

    [Fact]
    public void A_name_without_a_password_stays_outside_paths()
    {
        var mask = new UserNameMask();
        mask.AddUser("ann");

        Assert.Equal("ann in /home/ann", mask.Apply("ann in /home/ann"));
    }

    /// <summary>
    /// A log that hides names itself has paths left to hide. No file name of Windows has a colon, so the path has
    /// another name.
    /// </summary>
    [Fact]
    public async Task The_log_gets_the_names_and_hides_them()
    {
        var log = new SecretNames();
        var mask = new UserNameMask(log);

        await MockConfig
            .With("User ann", "ProxyJump me:flagword@lake", "IdentityFile ~/.ssh/%r_key")
            .ReadAsync(MockConfig.Query() with { LogMask = mask });

        var line = mask.Apply(Full("Read ~/ann_key for me:flagword"));
        Assert.Equal(Full("Read ~/%r_key for me:flagword"), line);
        Assert.Equal(Full("Read ~/%r_key for ..."), log.Apply(line));
    }

    [Fact]
    public void A_target_hides_the_users_of_its_route()
    {
        var far = new SshTarget("lake", "one:flagword") { KnownHosts = [] };
        var near = far with { User = "two:mockword", Route = new SshJump(far) };

        var mask = (near with { User = "ann", Route = new SshJump(near) }).MaskForLog();

        Assert.Equal("... ...", mask.Apply("one:flagword two:mockword"));
    }

    private sealed class OneInclude(string pattern, string found) : IConfigFiles
    {
        public Task<string?> ReadAsync(string path, CancellationToken cancel) =>
            Task.FromResult(path == found ? null : $"Include {pattern}");

        public IReadOnlyList<string> Find(string pattern, CancellationToken cancel) => [found];
    }

    private static string Full(string text) =>
        text.Replace("~", _folder, StringComparison.Ordinal)
            .Replace('/', Path.DirectorySeparatorChar);

    private static async Task<UserNameMask> Read(string user, params string[] lines)
    {
        var mask = new UserNameMask();
        await MockConfig
            .With(lines)
            .ReadAsync(MockConfig.Query() with { User = user, LogMask = mask });
        return mask;
    }
}
