using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>How a <c>ProxyCommand</c> is split and filled in without a shell.</summary>
public sealed class ProxyCommandLineTests
{
    private const string _home = "/mock home";

    private static readonly SshTarget _target = new("river.example", "me", 2222)
    {
        KnownHosts = [],
    };

    private static ProxyCommandProblem Refusal(
        string line,
        bool backslash = false,
        SshTarget? target = null,
        string name = "alias"
    ) =>
        Assert
            .Throws<ProxyCommandException>(() =>
                ProxyCommandLine.Read(line, target ?? _target, name, _home, backslash)
            )
            .Problem;

    [Theory]
    [InlineData("a b\tc", "a|b|c")]
    [InlineData("  a   b  ", "a|b")]
    [InlineData("a 'b c' \"d e\"", "a|b c|d e")]
    [InlineData("a b'c d'e\"f g\"", "a|bc def g")]
    [InlineData("a '' \"\" b", "a|||b")]
    [InlineData("a 'b\\c' '\"'", "a|b\\c|\"")]
    [InlineData("a '|&;<>(){}*?$`#~\\'", "a||&;<>(){}*?$`#~\\")]
    [InlineData("a \"|&;<>(){}*?#~'\"", "a||&;<>(){}*?#~'")]
    [InlineData("a b#c d~e [%h]:%p ! a=b", "a|b#c|d~e|[%h]:%p|!|a=b")]
    [InlineData("a \u00e9\ud83d\ude00", "a|\u00e9\ud83d\ude00")]
    // Not the plain blank or a tab, so it separates nothing.
    [InlineData("a b\u00a0c", "a|b\u00a0c")]
    public void A_line_splits_the_same_everywhere(string line, string words)
    {
        Assert.Equal(words, string.Join('|', ProxyCommandLine.Split(line, _home, false)));
        Assert.Equal(words, string.Join('|', ProxyCommandLine.Split(line, _home, true)));
    }

    [Theory]
    [InlineData("a b\\ c", "a|b c")]
    [InlineData("a \\| \\$x \\\\", "a|||$x|\\")]
    [InlineData("a \"b\\\"c\\\\d\\$e\\`f\"", "a|b\"c\\d$e`f")]
    [InlineData("a \"b\\nc\"", "a|b\\nc")]
    [InlineData("a b^c", "a|b^c")]
    public void A_backslash_quotes_as_in_a_shell(string line, string words) =>
        Assert.Equal(words, string.Join('|', ProxyCommandLine.Split(line, _home, false)));

    [Theory]
    [InlineData(@"C:\bin\a.exe -x \\srv\share\", @"C:\bin\a.exe|-x|\\srv\share\")]
    [InlineData("\"C:\\Program Files\\a.exe\" b", @"C:\Program Files\a.exe|b")]
    [InlineData("a \"C:\\x\\\" b", @"a|C:\x\|b")]
    public void A_backslash_is_a_letter_where_paths_have_it(string line, string words) =>
        Assert.Equal(words, string.Join('|', ProxyCommandLine.Split(line, _home, true)));

    [Theory]
    [InlineData("a | b")]
    [InlineData("a b|c")]
    [InlineData("a ; b")]
    [InlineData("a; b")]
    [InlineData("a && b")]
    [InlineData("a &")]
    [InlineData("a > b")]
    [InlineData("a 2>&1")]
    [InlineData("a < b")]
    [InlineData("a $HOME")]
    [InlineData("a \"$HOME\"")]
    [InlineData("a $(b)")]
    [InlineData("a \"$(b)\"")]
    [InlineData("a `b`")]
    [InlineData("a \"`b`\"")]
    [InlineData("(a)")]
    [InlineData("{ a")]
    [InlineData("a b}")]
    [InlineData("a *.c")]
    [InlineData("a ?")]
    [InlineData("a # b")]
    [InlineData("a ~")]
    [InlineData("a ~ b")]
    [InlineData("a ~me/b")]
    [InlineData("a ~'/b'")]
    [InlineData("~me/a")]
    [InlineData("a b=~/c")]
    [InlineData("a b:~/c")]
    public void A_line_for_a_shell_is_refused(string line)
    {
        Assert.Equal(ProxyCommandProblem.NeedsShell, Refusal(line));
        Assert.Equal(ProxyCommandProblem.NeedsShell, Refusal(line, backslash: true));
    }

    [Fact]
    public void The_escape_sign_of_cmd_is_refused_on_Windows_alone()
    {
        Assert.Equal(ProxyCommandProblem.NeedsShell, Refusal("a b^c", backslash: true));
        Assert.Equal(["a", "b^c"], ProxyCommandLine.Read("a b^c", _target, "x", _home, false));
    }

    [Theory]
    [InlineData("a 'b", ProxyCommandProblem.Unfinished)]
    [InlineData("a \"b", ProxyCommandProblem.Unfinished)]
    [InlineData("a \"b\\\"", ProxyCommandProblem.Unfinished)]
    [InlineData("a b\\", ProxyCommandProblem.Unfinished)]
    [InlineData("", ProxyCommandProblem.NoProgram)]
    [InlineData(" \t", ProxyCommandProblem.NoProgram)]
    [InlineData("'' a", ProxyCommandProblem.NoProgram)]
    [InlineData("%h a", ProxyCommandProblem.NoProgram)]
    [InlineData("/bin/%n a", ProxyCommandProblem.NoProgram)]
    [InlineData("a b\nc", ProxyCommandProblem.Damaged)]
    [InlineData("a 'b\nc'", ProxyCommandProblem.Damaged)]
    [InlineData("a b\0c", ProxyCommandProblem.Damaged)]
    [InlineData("a \u001b[2J", ProxyCommandProblem.Damaged)]
    [InlineData("a \u0085", ProxyCommandProblem.Damaged)]
    [InlineData("a \ufffd", ProxyCommandProblem.Damaged)]
    [InlineData("a %x", ProxyCommandProblem.Damaged)]
    [InlineData("a %", ProxyCommandProblem.Damaged)]
    [InlineData("a '%u'", ProxyCommandProblem.Damaged)]
    [InlineData("%x", ProxyCommandProblem.Damaged)]
    public void A_damaged_line_is_refused(string line, ProxyCommandProblem problem) =>
        Assert.Equal(problem, Refusal(line));

    /// <summary>An attribute cannot hold half a pair.</summary>
    [Fact]
    public void Half_a_pair_of_surrogates_is_refused() =>
        Assert.Equal(ProxyCommandProblem.Damaged, Refusal("a \ud83d b"));

    [Fact]
    public void Tokens_fill_a_word_and_make_no_second_one() =>
        Assert.Equal(
            ["a%h", "-W", "[river.example]:2222", "alias me%", "sh river.example"],
            ProxyCommandLine.Read(
                "a%%h -W [%h]:%p '%n %r%%' \"sh %h\"",
                _target,
                "alias",
                _home,
                hasBackslashPaths: false
            )
        );

    [Theory]
    [InlineData("a b")]
    [InlineData("a\tb")]
    [InlineData("a\nb")]
    [InlineData("a'b")]
    [InlineData("a\"b")]
    [InlineData("a;b")]
    [InlineData("$(b)")]
    [InlineData("a`b")]
    [InlineData("a|b")]
    [InlineData("a&b")]
    [InlineData("a\\")]
    [InlineData("\\b")]
    [InlineData("a\\\\b")]
    [InlineData("a\\b\\c")]
    [InlineData("a\\-b")]
    [InlineData("a\\.b")]
    [InlineData("a-\\b")]
    [InlineData("-a\\b")]
    [InlineData("a\\b c")]
    [InlineData("a\\b;c")]
    [InlineData("a%b")]
    [InlineData("a^b")]
    [InlineData("a!b")]
    [InlineData("a/b")]
    [InlineData("a\u202eb")]
    // Windows makes a quotation mark of it for older programs.
    [InlineData("a\u02bab")]
    [InlineData("\u00e9a")]
    [InlineData("..")]
    [InlineData(".a")]
    [InlineData("_")]
    [InlineData("@a")]
    [InlineData("+a")]
    [InlineData("-oProxyCommand=b")]
    [InlineData("-")]
    [InlineData("")]
    public void An_unsafe_value_is_refused(string value)
    {
        var user = _target with { User = value };
        var host = _target with { Host = value };

        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("a '%r'", target: user));
        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("a b%h", target: host));
        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("a %n", name: value));
        // Unused, it does no harm.
        Assert.Equal(["a", "2222"], ProxyCommandLine.Read("a %p", user, value, _home, false));
    }

    [Fact]
    public void Common_values_are_taken() =>
        Assert.Equal(
            ["a", "2001:db8::1", "me.b_c-d+e@corp.example", "h_1-x"],
            ProxyCommandLine.Read(
                "a %h %r %n",
                new SshTarget("2001:db8::1", "me.b_c-d+e@corp.example") { KnownHosts = [] },
                "h_1-x",
                _home,
                hasBackslashPaths: false
            )
        );

    [Fact]
    public void Only_a_user_can_have_a_domain()
    {
        const string name = @"CORP\me.x";
        var user = _target with { User = name };
        Assert.Equal(
            ["a", name, $"-u={name}"],
            ProxyCommandLine.Read("a %r -u=%r", user, "x", _home, false)
        );
        // A script could make another sign of the backslash and the letters after it.
        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("sh -c 'b \"%r\"'", target: user));

        var host = _target with { Host = name };
        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("a %h", target: host));
        Assert.Equal(ProxyCommandProblem.UnsafeValue, Refusal("a %n", name: name));
    }

    [Theory]
    [InlineData("~/bin/a ~/b", "/home/me", "/home/me/bin/a|/home/me/b")]
    [InlineData("a ~/'b c' ~/", "/home/me/", "a|/home/me/b c|/home/me/")]
    [InlineData("a '~/b' \"~/b\" b~/c", "/home/me", "a|~/b|~/b|b~/c")]
    // Its blank and its signs are a part of the name, and it has no token.
    [InlineData("~/a ~/%p", "/50%h $x's", "/50%h $x's/a|/50%h $x's/2222")]
    [InlineData("~/a", "/", "/a")]
    public void The_home_folder_starts_a_word(string line, string home, string words)
    {
        Assert.Equal(
            words,
            string.Join('|', ProxyCommandLine.Read(line, _target, "x", home, false))
        );
        Assert.Equal(
            words,
            string.Join('|', ProxyCommandLine.Read(line, _target, "x", home, true))
        );
    }

    [Fact]
    public void A_backslash_follows_the_home_folder_only_where_paths_have_it()
    {
        const string line = @"~\bin\a.exe ~\";
        Assert.Equal(
            [@"C:\Users\me\bin\a.exe", @"C:\Users\me\"],
            ProxyCommandLine.Read(line, _target, "x", @"C:\Users\me\", true)
        );
        Assert.Equal(ProxyCommandProblem.NeedsShell, Refusal(line));
    }

    [Fact]
    public void The_limit_holds_for_the_line_and_for_what_starts()
    {
        var most = "a " + new string('b', ProxyCommandLine.Longest - 2);
        Assert.Equal(2, ProxyCommandLine.Read(most, _target, "x", _home, false).Count);
        Assert.Equal(ProxyCommandProblem.TooLong, Refusal(most + "b"));

        // Its blanks are gone after the split, but the user has to read the line.
        var wide = "a" + new string(' ', ProxyCommandLine.Longest) + "b";
        Assert.Equal(ProxyCommandProblem.TooLong, Refusal(wide));

        var grows = "a " + string.Concat(Enumerable.Repeat("%h", 400));
        Assert.Equal(ProxyCommandProblem.TooLong, Refusal(grows));
        var many = "a" + string.Concat(Enumerable.Repeat(" %h", 400));
        Assert.Equal(ProxyCommandProblem.TooLong, Refusal(many));
    }

    [Fact]
    public void No_message_and_no_text_of_a_route_has_the_line()
    {
        var failure = Assert.Throws<ProxyCommandException>(() =>
            ProxyCommandLine.Read("a flagword | b", _target, "x", _home, false)
        );
        var route = new SshProgram("/bin/flagword", ["flagword"])
        {
            Folder = "/",
            Environment = new Dictionary<string, string> { ["A"] = "flagword" },
            Line = "flagword",
            Source = new ConfigSource("mock", 7, IsSystem: false),
        };

        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
        Assert.Equal("ProxyCommand from line 7", route.ToString());
        Assert.DoesNotContain(
            "flagword",
            (_target with { Route = route }).ToString(),
            StringComparison.Ordinal
        );
    }

    /// <summary>
    /// A line that is taken has the words of the system's shell. The letters name no program and no file, and the
    /// shell only prints them, in an empty folder.
    /// </summary>
    [Fact]
    public async Task A_line_that_is_taken_reads_as_in_the_systems_shell()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no sh.");
        using var folder = new TemporaryFolder();
        var random = new SeededRandom(TestSettings.FuzzSeed);
        // A slash comes only after a tilde, so that no pattern can name a file outside the empty folder.
        string[] signs =
        [
            .. "ab  \t''\"\"\\\\=:!,%-.[]~#$`*?;|&<>(){}^".Select(each => each.ToString()),
            " ~/",
            "~/",
        ];
        var lines = new List<string>();
        var expected = new List<string>();
        while (lines.Count < 3000)
        {
            var line = string.Concat(
                Enumerable
                    .Range(0, random.Next(1, 14))
                    .Select(_ => signs[random.Next(signs.Length)])
            );
            // A lone bracket pair is a pattern for the shell, which matches nothing in the folder and so stays.
            try
            {
                var words = ProxyCommandLine.Split(line, _home, hasBackslashPaths: false);
                expected.Add(string.Concat(words.Select(word => word + "\n")) + "=\n");
                lines.Add(line);
            }
            catch (ProxyCommandException)
            {
                // Refused, so nothing runs.
            }
        }
        Assert.Contains(expected, each => each.Contains(_home, StringComparison.Ordinal));
        var script =
            $"HOME='{_home}'\n"
            + string.Concat(
                lines.Select(line =>
                    $"set -- {line}\nfor each do printf '%s\\n' \"$each\"; done\necho =\n"
                )
            );
        var path = folder.File("script");
        await File.WriteAllTextAsync(path, script, TestContext.Current.CancellationToken);

        var output = await ChildTest.OutputAsync(
            "/bin/sh",
            ["-c", "cd \"$1\" && mkdir empty && cd empty && . \"$2\"", "sh", folder.Path, path]
        );

        Assert.Equal(string.Concat(expected), output);
    }
}
