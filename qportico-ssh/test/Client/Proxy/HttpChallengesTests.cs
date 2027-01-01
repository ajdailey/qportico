using QPortico.Ssh.Client.Proxy;

namespace QPortico.Ssh.Tests.Client.Proxy;

public sealed class HttpChallengesTests
{
    [Theory]
    [InlineData(" Basic realm=\"mock\"", "Basic")]
    [InlineData("Basic", "Basic")]
    [InlineData("NTLM, Negotiate , Basic realm=\"a\"", "NTLM Negotiate Basic")]
    // Its parameters stand between commas too, and one of them names another login in quotation marks.
    [InlineData(
        "Digest realm=\"a, Basic b\", nonce=\"x\\\", Basic\", qop = auth, Basic realm=x",
        "Digest Basic"
    )]
    [InlineData("Negotiate YWJj==", "Negotiate")]
    [InlineData("Digest\trealm=x", "Digest")]
    [InlineData("realm=\"x\"", "")]
    [InlineData("Digest realm=\"never closed, Basic", "Digest")]
    [InlineData(", ,,", "")]
    [InlineData("<b>, Basic\u00e9", "")]
    [InlineData("\"\\", "")]
    // Damage that hides a Digest must not hide that there is one.
    [InlineData("Basic realm=\"a, Digest realm=a, nonce=b, qop=auth", "Digest Basic")]
    [InlineData("Basic realm=a; digest realm=a, nonce=b", "Digest Basic")]
    [InlineData("Digest; realm=a, Basic realm=b", "Digest Basic")]
    [InlineData("Basic realm=\"a Digest\"", "Basic")]
    public void The_names_of_the_logins_are_found(string value, string names) =>
        Assert.Equal(names, string.Join(' ', HttpChallenges.Read(value).Select(each => each.Name)));

    [Fact]
    public void A_name_has_at_most_32_characters()
    {
        var longest = new string('a', HttpChallenges.LongestName);

        Assert.Equal(longest, Assert.Single(HttpChallenges.Read($"{longest}, {longest}a")).Name);
    }
}
