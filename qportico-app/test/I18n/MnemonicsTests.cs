using QPortico.App.I18n;

namespace QPortico.App.Tests.I18n;

public sealed class MnemonicsTests
{
    [Theory]
    [InlineData("_File", 'F', "File")]
    [InlineData("Reset _Zoom", 'Z', "Reset Zoom")]
    [InlineData("Cancel", null, "Cancel")]
    [InlineData("a__b", null, "a_b")]
    [InlineData("a__b _c", 'C', "a_b c")]
    [InlineData("end_", null, "end_")]
    public void A_label_has_a_key_and_a_text(string label, char? key, string plain)
    {
        Assert.Equal(key, Mnemonics.Key(label));
        Assert.Equal(plain, Mnemonics.Plain(label));
    }

    [Theory]
    [InlineData("db_server_1")]
    [InlineData("__x_")]
    public void Literal_text_has_no_key_and_shows_as_it_is(string text)
    {
        Assert.Null(Mnemonics.Key(Mnemonics.Literal(text)));
        Assert.Equal(text, Mnemonics.Plain(Mnemonics.Literal(text)));
    }
}
