using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>The repeats of a key that opened a window or a flyout press nothing in it.</summary>
public sealed class HeldKeyWindowTests : IDisposable
{
    private readonly Window _window = new() { Width = 300, Height = 300 };
    private readonly Button _opener = new() { Content = "open" };
    private readonly Button _inside = new() { Content = "mock" };
    private int _count;

    public HeldKeyWindowTests()
    {
        HeldKey.Register();
        HeldKey.Clock = new StoppedClock();
        _inside.Click += (_, _) => _count++;
        _window.Content = _opener;
        _window.Show();
        // The window becomes active, which ends the hold of a key.
        Dispatcher.UIThread.RunJobs();
        Assert.True(_opener.Focus());
    }

    public void Dispose()
    {
        HeldKey.Clock = TimeProvider.System;
        _window.Close();
    }

    [AvaloniaFact]
    public void A_held_Enter_that_opened_a_window_does_nothing_in_it()
    {
        var dialog = new Window { Content = _inside };
        _opener.Click += (_, _) => _ = dialog.ShowDialog(_window);

        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(_inside.Focus());
        PressOnce(dialog);
        dialog.Close();
    }

    [AvaloniaFact]
    public void A_held_Enter_that_opened_a_flyout_does_nothing_in_it()
    {
        var flyout = new Flyout { Content = _inside };
        _opener.Click += (_, _) =>
        {
            HeadlessApplication.WithPopupWindows(() => flyout.ShowAt(_opener));
            // As a control does that takes the focus when it opens.
            HeldKey.Spend();
        };

        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.True(_inside.Focus());
        PressOnce(Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(_inside)));
        flyout.Hide();
    }

    /// <summary>An input method or a list of signs types without a key.</summary>
    [AvaloniaFact]
    public void A_dropped_key_keeps_no_text_from_another_window()
    {
        ModifiedKeys.Register();
        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        var field = new TextBox();
        var other = new Window { Content = field };
        other.Show();
        Assert.True(field.Focus());

        other.KeyTextInput("a");

        Assert.Equal("a", field.Text);
        other.Close();
    }

    /// <summary>Two repeats, the release, and a press that counts.</summary>
    private void PressOnce(TopLevel root)
    {
        root.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        root.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(0, _count);
        root.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        root.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        root.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(1, _count);
    }
}
