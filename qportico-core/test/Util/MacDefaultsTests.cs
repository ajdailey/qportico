using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

/// <summary>The settings of macOS that this program chooses for itself.</summary>
public sealed class MacDefaultsTests
{
    [Fact]
    public void A_chosen_value_counts_in_this_process()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS has them.");
        var name = $"QPorticoMock{Guid.NewGuid():N}";

        Assert.Null(MacDefaults.Read(name));
        MacDefaults.Choose(name, true);
        Assert.True(MacDefaults.Read(name));
        MacDefaults.Choose(name, false);
        Assert.False(MacDefaults.Read(name));
    }

    /// <summary>The user can have set it; the value that counts is then theirs.</summary>
    [Fact]
    public void A_held_key_has_a_choice_after_the_start()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS offers accents for a held key.");

        new MacTraits().RepeatHeldKeys();

        Assert.NotNull(MacDefaults.Read(MacDefaults.HeldKeyOffersAccents));
    }

    [Fact]
    public void Other_systems_need_nothing()
    {
        new LinuxTraits().RepeatHeldKeys();
        new WindowsTraits().RepeatHeldKeys();
    }
}
