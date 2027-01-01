using QPortico.App.Hosts;

namespace QPortico.App.Tests.Hosts;

public sealed class HostRulesTests
{
    [Theory]
    [InlineData("me:flagword@river")]
    [InlineData("me:flagword@two words")]
    [InlineData("me:flag word@river")]
    [InlineData("me:flag@word@river")]
    [InlineData("me:flag:word@river")]
    [InlineData("me:@@river")]
    [InlineData("Lab me:flagword@river")]
    [InlineData("Lab: me:flagword@river")]
    [InlineData("me:flagword@river @ home")]
    [InlineData("me:flagword@river\u200b")]
    [InlineData("ssh://me:flagword@river:22")]
    public void A_name_that_can_hold_a_password_is_refused(string name)
    {
        Assert.Equal(NameProblem.LikeLogin, HostRules.CheckName(name));
        Assert.Equal(NameProblem.LikeLogin, HostList.Empty.CheckHostName(name, null));
        Assert.Equal(NameProblem.LikeLogin, HostList.Empty.CheckGroupName(name, null));
    }

    [Fact]
    public void Its_reason_goes_before_the_length() =>
        Assert.Equal(
            NameProblem.LikeLogin,
            HostRules.CheckName("me:flagword@" + new string('a', HostRules.LongestName))
        );

    [Theory]
    [InlineData("Database, main")]
    [InlineData("Lab: river")]
    [InlineData("Lab: river @ home")]
    [InlineData("Ann @ home: river")]
    [InlineData("12:30 @ home")]
    [InlineData("a:b")]
    [InlineData(":")]
    [InlineData("@")]
    public void Another_name_stays_allowed(string name) =>
        Assert.Equal(NameProblem.None, HostRules.CheckName(name));

    [Theory]
    [InlineData("ann@river")]
    [InlineData("river @home")]
    [InlineData("river:22")]
    [InlineData("-l")]
    public void An_address_and_an_option_have_their_own_reason(string name) =>
        Assert.Equal(NameProblem.LikeAddress, HostRules.CheckName(name));

    /// <summary>The name came into the file by an editor.</summary>
    [Fact]
    public void A_refused_name_finds_no_host()
    {
        const string name = "me:flagword@two words";
        var list = new HostList([], [new("a", name, "a") { Flaws = HostFlaws.Name }]);

        Assert.Null(list.Named(name));
    }
}
