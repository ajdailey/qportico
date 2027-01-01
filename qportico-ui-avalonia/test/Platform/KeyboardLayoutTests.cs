using System.Diagnostics;
using Avalonia.Input;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>The keyboard layout of the system that runs the tests.</summary>
public sealed class KeyboardLayoutTests
{
    /// <summary>The system has a layout for a computer without a keyboard too.</summary>
    [Fact]
    public void Windows_tells_what_the_keys_type()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Asks Windows");
        var layout = new WindowsKeyboardLayout();
        var table = layout.Table();

        Assert.NotNull(table);
        Assert.Same(table, layout.Table());
        Assert.Equal(new KeySigns(" ", " "), table[0x20]);
        Assert.Equal(" ", layout.Find(Event(KnownPlatformKeyInfoFormats.Win32, 0x20))?.Alone);
        for (var key = 'A'; key <= 'Z'; key++)
        {
            var signs = table[key];
            Assert.NotNull(signs);
            Assert.NotEqual(signs.Value.Alone, signs.Value.Shifted);
        }
        // Escape, and a key that does not exist.
        Assert.Null(table[0x1b]);
        Assert.Null(table[1000]);
    }

    /// <summary>The system ends a process that asks from another thread than the first.</summary>
    [Fact]
    public async Task MacOS_tells_it_to_the_first_thread_only()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Asks macOS");
        Assert.Null(new MacKeyboardLayout().Table());

        var program = Environment.ProcessPath!;
        string[] assembly =
            Path.GetFileNameWithoutExtension(program) == "dotnet"
                ? [typeof(KeyboardProbe).Assembly.Location]
                : [];
        var (code, output, errors) = await ChildProcess.RunAsync(
            new ProcessStartInfo(program, [.. assembly, KeyboardProbe.Mark]),
            TestContext.Current.CancellationToken
        );

        Assert.True(code == 0, output + errors);
        var keys = output.Split('\n');
        // The space bar.
        Assert.Contains("49    ", keys);
        Assert.InRange(keys.Length, 45, 128);
    }

    [Fact]
    public void A_key_of_another_system_is_unknown()
    {
        var e = Event("mock", 0x20);

        Assert.Null(new WindowsKeyboardLayout().Find(e));
        Assert.Null(new MacKeyboardLayout().Find(e));
        Assert.Null(new X11KeyboardLayout().Find(e));
    }

    private static KeyEventArgs Event(string format, uint key) =>
        new()
        {
            PlatformKeyInfo = new PlatformKeyInfo(format) { ScanCode = key, VirtualKey = key },
        };
}
