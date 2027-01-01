using System.Net.Sockets;
using QPortico.Core.Ssh;

namespace QPortico.Core.Tests.Ssh;

public sealed class SshTargetTests
{
    private static readonly SshTarget _target = new("river", "someone") { KnownHosts = [] };

    [Theory]
    [InlineData("LANG", "de_DE.ISO-8859-1", "de_DE.UTF-8")]
    [InlineData("LANG", "de_DE", "de_DE.UTF-8")]
    [InlineData("LANG", "de_DE.UTF-8", "de_DE.UTF-8")]
    [InlineData("LANG", "de_DE.utf8", "de_DE.UTF-8")]
    [InlineData("LC_ALL", "de_DE.ISO-8859-15@euro", "de_DE.UTF-8")]
    [InlineData("LC_ALL", "de_DE@euro", "de_DE.UTF-8")]
    [InlineData("LC_CTYPE", "sr_RS@latin", "sr_RS.UTF-8@latin")]
    [InlineData("LC_TIME", "C", "C.UTF-8")]
    [InlineData("LC_TIME", "POSIX", "C.UTF-8")]
    [InlineData("LC_MESSAGES", "es_419", "es_419.UTF-8")]
    [InlineData("LANG", "de", "de.UTF-8")]
    [InlineData("LC_MOCK", "anything else", "anything else")]
    [InlineData("LANGUAGE", "de:en", "de:en")]
    [InlineData("lang", "x y", "x y")]
    [InlineData("MOCK_1", "", "")]
    [InlineData("_", "\u00FC \U0001F600", "\u00FC \U0001F600")]
    public void A_variable_is_taken_and_a_locale_is_UTF_8(string name, string value, string sent)
    {
        var variable = new SshVariable(name, value);

        Assert.Equal((name, sent), (variable.Name, variable.Value));
    }

    [Theory]
    [InlineData("", "a")]
    [InlineData("1A", "a")]
    [InlineData("A-B", "a")]
    [InlineData("A B", "a")]
    [InlineData("A=B", "a")]
    [InlineData("\u00C4", "a")]
    [InlineData("A\n", "a")]
    [InlineData("MOCK", "mock\nvalue")]
    [InlineData("MOCK", "mock\0value")]
    [InlineData("MOCK", "mock\u0085value")]
    [InlineData("LANG", "")]
    [InlineData("LANG", "UTF-8")]
    [InlineData("LANG", "de_DE.")]
    [InlineData("LANG", "de_DE@")]
    [InlineData("LANG", "de_")]
    [InlineData("LANG", "de DE")]
    [InlineData("LC_ALL", "../../mock")]
    [InlineData("LC_ALL", "de_DE;mock")]
    public void A_wrong_variable_is_refused_without_its_value(string name, string value)
    {
        var e = Assert.Throws<ArgumentException>(() => new SshVariable(name, value));

        Assert.DoesNotContain("mock", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sizes_are_bounded()
    {
        var name = new string('A', SshVariable.LongestName);
        var value = new string('\u00FC', SshVariable.LongestValue / 2);
        _ = new SshVariable(name, value);
        Assert.Throws<ArgumentException>(() => new SshVariable(name + "A", value));
        Assert.Throws<ArgumentException>(() => new SshVariable(name, value + "a"));

        var variables = Enumerable
            .Range(0, SshTarget.MostVariables)
            .Select(i => new SshVariable($"A{i}", ""))
            .ToList();
        Assert.Equal(variables, (_target with { Variables = variables }).Variables);
        variables.Add(new SshVariable("B", ""));
        Assert.Throws<ArgumentException>(() => _target with { Variables = variables });

        var command = new string('\u00FC', SshTarget.LongestCommand / 2);
        Assert.Equal(command, (_target with { StartCommand = command }).StartCommand);
        Assert.Throws<ArgumentException>(() => _target with { StartCommand = command + "a" });
    }

    [Fact]
    public void Names_are_unique_and_the_list_is_a_copy()
    {
        var variables = new List<SshVariable> { new("A", "1"), new("a", "2") };
        var target = _target with { Variables = variables };

        variables.Add(new SshVariable("A", "3"));

        Assert.Equal(2, target.Variables.Count);
        Assert.Throws<ArgumentException>(() => _target with { Variables = variables });
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" \t\n", false)]
    [InlineData("mock\0", false)]
    [InlineData("mock\r\n", false)]
    [InlineData("mock\u001B[0m", false)]
    [InlineData("mock\u009B", false)]
    [InlineData("tmux new -A\n\techo \u00FC", true)]
    [InlineData(null, true)]
    public void A_start_command_is_checked(string? command, bool allowed)
    {
        if (allowed)
        {
            Assert.Equal(command, (_target with { StartCommand = command }).StartCommand);
            return;
        }
        var e = Assert.Throws<ArgumentException>(() => _target with { StartCommand = command });
        Assert.DoesNotContain("mock", e.Message, StringComparison.Ordinal);
    }

    /// <summary>A text form gets into a log or a failure report.</summary>
    [Fact]
    public void The_text_form_leaves_out_what_can_be_a_secret()
    {
        var target = _target with { StartCommand = "mock", Variables = [new("TOKEN", "mock")] };

        Assert.Equal("someone@river:22", target.ToString());
        Assert.Equal("TOKEN", target.Variables[0].ToString());
    }

    /// <summary>The user of <c>name:password@host</c> holds a password.</summary>
    [Theory]
    [InlineData("river", "river:2222")]
    [InlineData("2001:db8::1", "[2001:db8::1]:2222")]
    public void The_address_for_the_log_has_no_user(string host, string address) =>
        Assert.Equal(address, new SshTarget(host, "me:flagword", 2222) { KnownHosts = [] }.Address);

    [Theory]
    [InlineData(null, true)]
    [InlineData(AddressFamily.InterNetwork, true)]
    [InlineData(AddressFamily.InterNetworkV6, true)]
    [InlineData(AddressFamily.Unix, false)]
    [InlineData(AddressFamily.Unspecified, false)]
    public void Only_two_kinds_of_address_can_be_required(AddressFamily? family, bool allowed)
    {
        if (allowed)
        {
            Assert.Equal(family, (_target with { AddressFamily = family }).AddressFamily);
            return;
        }
        Assert.Throws<ArgumentException>(() => _target with { AddressFamily = family });
    }

    [Fact]
    public void An_answer_nobody_gave_is_no() => Assert.Equal(SshTrust.No, default);
}
