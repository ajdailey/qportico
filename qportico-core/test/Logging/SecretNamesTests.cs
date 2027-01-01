using QPortico.Core.Logging;

namespace QPortico.Core.Tests.Logging;

public sealed class SecretNamesTests
{
    private readonly SecretNames _names = new();

    [Theory]
    [InlineData("me:flagword@river")]
    [InlineData("me:flagword@")]
    [InlineData("me:flagword@two words:x")]
    [InlineData("ssh://me:flagword@river:22")]
    [InlineData("SSH://me:flagword@river/x")]
    public void The_user_of_a_destination_counts_also_when_the_rest_is_damaged(string text)
    {
        _names.AddDestination(text);

        Assert.Equal("for ... or ...", _names.Apply("for me:flagword or flagword"));
    }

    [Fact]
    public void A_password_can_have_an_at_sign()
    {
        _names.AddDestination("me:flag@word@river");

        Assert.Equal("... at river", _names.Apply("me:flag@word at river"));
    }

    [Theory]
    [InlineData("river:2222")]
    [InlineData("ann@river:2222")]
    [InlineData("::1")]
    // Or after it.
    [InlineData(":@river")]
    [InlineData("ann:@river")]
    [InlineData("ssh://@river")]
    [InlineData("")]
    public void Without_a_colon_in_the_user_nothing_is_hidden(string text)
    {
        _names.AddDestination(text);

        Assert.Equal($"for {text} ann", _names.Apply($"for {text} ann"));
    }

    [Fact]
    public void Without_a_name_the_text_is_not_even_copied()
    {
        var text = new string('x', 10);
        _names.Add("ann");

        Assert.Same(text, _names.Apply(text));
    }

    /// <summary>A name that is used again counts as new.</summary>
    [Fact]
    public void The_oldest_names_go()
    {
        for (var i = 0; i < SecretNames.Most; i++)
        {
            _names.Add($"n{i}:x");
        }
        _names.Add("n0:x");

        _names.Add("new:x");

        Assert.Equal("... n1:x ... ...", _names.Apply("n0:x n1:x n2:x new:x"));
    }
}
