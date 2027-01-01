using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>What the errors of a program show of its arguments.</summary>
public sealed class ProgramMaskTests
{
    private static string Mask(string text, string[] arguments, string user = "me")
    {
        var target = new SshTarget("river.example", user, 2222) { KnownHosts = [] };
        return new ProgramMask(arguments, target).Apply(text, text.Length);
    }

    [Theory]
    [InlineData("flagword", "bad: flagword", "bad: ...")]
    [InlineData("flagword", "bad:flagword1, \"flagword\"", "bad:...1, \"...\"")]
    [InlineData("--login=alice:flagword", "bad --login=alice:flagword", "bad ...")]
    [InlineData("--login=alice:flagword", "alice:flagword is wrong", "... is wrong")]
    [InlineData("--login=alice:flagword", "flagword is wrong", "... is wrong")]
    [InlineData("-pflagword", "flagword is wrong", "... is wrong")]
    [InlineData("-x -pflagword", "flagword is wrong", "... is wrong")]
    [InlineData("http://alice:flagword@lake.example", "flagword is wrong", "... is wrong")]
    // A sign in a password separates nothing when all of it is there.
    [InlineData("--key=ab/c=:def", "ab/c=:def is wrong", "... is wrong")]
    [InlineData("mock -p 'flag word' | cat", "sh: -p 'flag word' | cat", "sh: ...")]
    [InlineData("mock -p flagword | cat", "sh: flagword: not found", "sh: ...: not found")]
    [InlineData("mock -p \\\"flagword\\\"", "flagword is wrong", "... is wrong")]
    public void A_repeated_part_is_hidden(string argument, string text, string shown) =>
        Assert.Equal(shown, Mask(text, [argument]));

    [Theory]
    [InlineData("flagword flagword2", "flagword2", "...")]
    [InlineData("mock:flag flag:word", "mock:flag:word", "...")]
    [InlineData("flag:word word:mock", "flag:word:mock", "...")]
    public void The_longest_part_wins_and_parts_can_overlap(
        string arguments,
        string text,
        string shown
    ) => Assert.Equal(shown, Mask(text, arguments.Split(' ')));

    [Theory]
    [InlineData("river.example", "2222", "me", "connect to river.example port 2222 as me failed")]
    [InlineData("-W", "[river.example]:2222", "", "no way to [river.example]:2222")]
    [InlineData("me@river.example", "", "", "me@river.example: no route")]
    [InlineData("-v", "abc", "a=b", "-v abc a=b: about to fail")]
    // Starts as an argument does.
    [InlineData("mock-one", "", "", "a mock error")]
    // The word is a part of the host's name.
    [InlineData("sh", "-c", "nc river 2222", "river.example is gone")]
    public void The_destination_and_short_arguments_stay(
        string first,
        string second,
        string third,
        string text
    ) => Assert.Equal(text, Mask(text, [first, second, third]));

    [Fact]
    public void A_user_with_a_domain_stays_and_one_with_a_password_does_not()
    {
        Assert.Equal(
            @"no CORP\alice here",
            Mask(@"no CORP\alice here", [@"CORP\alice"], @"CORP\alice")
        );
        Assert.Equal(
            "no ... here",
            Mask("no alice:flagword here", ["alice:flagword"], "alice:flagword")
        );
    }

    [Fact]
    public void An_address_stays_as_a_whole()
    {
        var target = new SshTarget("2001:db8::1", "me") { KnownHosts = [] };
        const string Text = "connect to 2001:db8::1 port 22: 2001:db8::1 is gone";

        Assert.Equal(
            Text,
            new ProgramMask(["[2001:db8::1]:22", "2001:db8::1"], target).Apply(Text, Text.Length)
        );
    }

    /// <summary>
    /// Only the first 8,192 characters of a line are read. What a mask makes shorter must not bring the start of a
    /// secret at that place into view.
    /// </summary>
    [Fact]
    public async Task A_cut_line_shows_no_start_of_a_secret()
    {
        var script = "mock flagword" + new string('x', ProxyCommandLine.Longest - 100);
        var log = new TestLog();
        var target = new SshTarget("river.example", "me") { KnownHosts = [] };
        var errors = new ProgramErrors(
            log,
            TimeProvider.System,
            "mock program",
            new ProgramMask([script], target)
        );
        // The third one is cut.
        var line = $"1 {script} 2 {script} 3 {script} 4\nnext";

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(line));
        await errors.ReadAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal("1 ... 2 ...\nnext", errors.Text);
        Assert.Equal(
            ["The mock program wrote: 1 ... 2 ...", "The mock program wrote: next"],
            log.Lines
        );
    }
}
