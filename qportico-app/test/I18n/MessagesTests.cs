using System.Collections;
using System.Globalization;
using System.Resources;
using QPortico.App.I18n;

namespace QPortico.App.Tests.I18n;

public sealed class MessagesTests
{
    [Fact]
    public void The_enum_and_the_resource_file_name_the_same_entries()
    {
        var resources = new ResourceManager(
            "QPortico.App.I18n.Messages",
            typeof(Messages).Assembly
        );
        var entries = resources
            .GetResourceSet(CultureInfo.InvariantCulture, true, false)!
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .Order(StringComparer.Ordinal);

        Assert.Equal(Enum.GetNames<UiText>().Order(StringComparer.Ordinal), entries);
    }

    [Fact]
    public void Every_text_names_the_log_as_the_menu_does()
    {
        var item = Mnemonics.Plain(Messages.Get(UiText.CommandShowLog));
        var command = $"see {Mnemonics.Plain(Messages.Get(UiText.MenuHelp))} > {item}.";

        var texts = Enum.GetValues<UiText>()
            .Where(text => text != UiText.CommandShowLog)
            .Select(Messages.Get)
            .Where(text => text.Contains(item, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Contains(Messages.Get(UiText.FailureOther), texts);
        Assert.All(texts, text =>
            Assert.Contains(command, text, StringComparison.OrdinalIgnoreCase)
        );
    }

    [Theory]
    [InlineData(UiText.SessionPictureArriving, UiText.ButtonShowOutput)]
    [InlineData(UiText.SessionOutputHidden, UiText.ButtonShowOutput)]
    [InlineData(UiText.SessionAgentPaused, UiText.ButtonAllowQuestions)]
    [InlineData(UiText.FailureProgramNotAllowed, UiText.ButtonProgramOnce)]
    [InlineData(UiText.FailureProgramNotAllowed, UiText.ButtonProgramAlways)]
    public void A_text_names_a_button_as_it_reads(UiText text, UiText button) =>
        Assert.Contains(
            Mnemonics.Plain(Messages.Get(button)),
            Messages.Get(text),
            StringComparison.Ordinal
        );

    [Fact]
    public void Format_fills_the_placeholder() =>
        Assert.Equal("QPortico 1.2.3", Messages.Format(UiText.DetailsVersion, "1.2.3"));
}
