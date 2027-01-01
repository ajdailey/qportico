using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Tests.Session;

namespace QPortico.Ui.Tests.Session;

/// <summary>
/// The keys of the window's own commands, and keys that are down when the focus goes, in the window: a program that
/// asked for releases must see neither half of the first and both of the second.
/// </summary>
public sealed class HeldKeyTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task A_shortcut_sends_only_its_modifier_keys()
    {
        var (_, emulator) = await _fixture.Open();
        var before = emulator.Calls.Count;

        Window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Control);
        const RawInputModifiers Held = RawInputModifiers.Control | RawInputModifiers.Shift;
        Window.KeyPressQwerty(PhysicalKey.A, Held);
        Window.KeyPressQwerty(PhysicalKey.A, Held);
        Window.KeyReleaseQwerty(PhysicalKey.A, Held);
        Window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Control);
        Window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);

        var sent = await Keys(emulator, before, "Release LeftControl");
        Assert.Contains("select all", emulator.Calls);
        Assert.Equal(
            ["Press LeftControl", "Press LeftShift", "Release LeftShift", "Release LeftControl"],
            sent
        );
    }

    [AvaloniaFact]
    public async Task Alt_reaches_the_program_although_the_window_takes_it()
    {
        var (_, emulator) = await _fixture.Open();
        var before = emulator.Calls.Count;

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.Equal(
            ["Press LeftAlt", "press Character", "Release Character", "Release LeftAlt"],
            await Keys(emulator, before, "Release LeftAlt")
        );
    }

    /// <summary>Another control gets the releases then.</summary>
    [AvaloniaFact]
    public async Task Losing_the_focus_releases_the_keys_before_the_program_learns_of_it()
    {
        var (_, emulator) = await _fixture.Open();
        var before = emulator.Calls.Count;

        Window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
        Window.FocusManager!.Focus(null);
        Window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        Window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
        _fixture.Terminal.Focus();

        Assert.Equal(
            [
                "press Up",
                "Press LeftShift",
                "Release Up",
                "Release LeftShift",
                "focus False",
                "focus True",
            ],
            await Keys(emulator, before, "focus True")
        );
    }

    private static async Task<IEnumerable<string>> Keys(
        FakeEmulator emulator,
        int before,
        string last
    )
    {
        await Wait.Until(() => emulator.Calls.Skip(before).Contains(last));
        return emulator
            .Calls.Skip(before)
            .Where(call => call.Split(' ')[0] is "press" or "Press" or "Release" or "focus");
    }
}
