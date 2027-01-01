using QPortico.App.Command;

namespace QPortico.App.Tests.Command;

public sealed class KeymapTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_stroke_is_bound_twice(bool mac)
    {
        var strokes = Keymap.Defaults(mac).Bindings.Select(binding => binding.Stroke).ToList();

        Assert.Equal(strokes.Distinct(), strokes);
    }

    [Fact]
    public void Ctrl_with_a_letter_or_the_comma_is_left_to_the_program() =>
        Assert.DoesNotContain(Keymap.Defaults(mac: false).Bindings, binding =>
            binding.Stroke is { Shift: false, Key: <= StrokeKey.Comma }
        );

    [Fact]
    public void A_menu_shows_the_first_stroke_in_the_words_of_the_platform()
    {
        Assert.Equal("Ctrl+Shift+C", Keymap.Defaults(mac: false).MenuText(CommandId.Copy));
        Assert.Equal("Cmd+C", Keymap.Defaults(mac: true).MenuText(CommandId.Copy));
        Assert.Equal("Ctrl+Shift+,", Keymap.Defaults(mac: false).MenuText(CommandId.Preferences));
        Assert.Equal("Cmd+,", Keymap.Defaults(mac: true).MenuText(CommandId.Preferences));
        Assert.Equal("Ctrl+=", Keymap.Defaults(mac: false).MenuText(CommandId.ZoomIn));
        Assert.Equal("", Keymap.Defaults(mac: false).MenuText(CommandId.About));
        Assert.Equal("", Keymap.Defaults(mac: true).MenuText(CommandId.Exit));
    }

    [Fact]
    public void Ctrl_Shift_minus_runs_nothing()
    {
        var keymap = Keymap.Defaults(mac: false);

        Assert.Equal(CommandId.ZoomOut, keymap.Find(new KeyStroke(StrokeKey.Minus)));
        Assert.Null(keymap.Find(new KeyStroke(StrokeKey.Minus, Shift: true)));
    }
}
