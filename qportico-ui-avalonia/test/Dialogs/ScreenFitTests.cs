using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.Hosts;
using QPortico.App.View;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Dialogs;

/// <summary>Windows on a screen that is too low for them, as with a scaling of 200 %.</summary>
public sealed class ScreenFitTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(CommandId.Preferences, "DebugBox", "OkButton")]
    [InlineData(CommandId.Connect, "PortBox", "ConnectButton")]
    public void The_content_scrolls_and_the_buttons_show(
        CommandId command,
        string last,
        string button
    )
    {
        var area = _fixture.Window.Screens.Primary!.WorkingArea;
        // Leaves 200 for the window with its title bar.
        _fixture.Window.SetRenderScaling(area.Height / 200.0);

        _fixture.Choose(command);

        var window = Assert.Single(_fixture.Window.OwnedWindows);
        Settle(window);
        Assert.Equal(200 - ScreenFit.TitleBar, window.ClientSize.Height);
        IsInside(window, window.FindControl<Button>(button)!);
        IsInside(window, window.FindControl<Button>("CancelButton")!);
        var scroll = window
            .GetVisualDescendants()
            .OfType<ScrollViewer>()
            .First(each => each.IsVisualAncestorOf(window.FindControl<Control>(last)!));
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);

        window.FindControl<Control>(last)!.BringIntoView();
        Settle(window);
        IsInside(window, window.FindControl<Control>(last)!);
        window.Close();
    }

    [AvaloniaFact]
    public void The_edit_window_of_a_host_scrolls_too()
    {
        var area = _fixture.Window.Screens.Primary!.WorkingArea;
        _fixture.Window.SetRenderScaling(area.Height / 200.0);

        var window = (HostDialog)
            _fixture.Window.Hosts.Edit(
                new HostEditForm("Main", "", "", ""),
                new HostEditOptions("mock") { Groups = [] }
            );
        window.ShowError("mock reason", HostFlaws.Port);

        // The field with the error has the focus, and shows.
        Settle(window);
        Assert.Equal(200 - ScreenFit.TitleBar, window.ClientSize.Height);
        IsInside(window, window.FindControl<TextBox>("PortBox")!);
        IsInside(window, window.FindControl<Button>("SaveButton")!);
        Assert.True(window.FindControl<TextBlock>("ErrorText")!.Bounds.Height > 0);
        window.Close();
    }

    /// <summary>The field that gets the focus with Tab shows.</summary>
    [AvaloniaFact]
    public void Tab_scrolls_to_the_field()
    {
        var area = _fixture.Window.Screens.Primary!.WorkingArea;
        _fixture.Window.SetRenderScaling(area.Height / 200.0);
        _fixture.Choose(CommandId.Preferences);
        var window = Assert.Single(_fixture.Window.OwnedWindows);
        Settle(window);
        var box = window.FindControl<CheckBox>("DebugBox")!;

        for (var press = 0; press < 20 && !box.IsFocused; press++)
        {
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        }

        Assert.True(box.IsFocused);
        Settle(window);
        IsInside(window, box);
        window.Close();
    }

    [AvaloniaFact]
    public void A_window_that_grows_at_the_lower_edge_moves_up()
    {
        var area = _fixture.Window.Screens.Primary!.WorkingArea;
        _fixture.Choose(CommandId.Connect);
        var window = Assert.Single(_fixture.Window.OwnedWindows);
        Settle(window);
        window.Position = new PixelPoint(0, area.Bottom - (int)window.ClientSize.Height);

        WindowFixture.Click(window.FindControl<Button>("ConnectButton")!);
        Settle(window);

        Assert.True(window.FindControl<LiveArea>("ErrorArea")!.IsOpen);
        Assert.True(
            window.Position.Y + window.ClientSize.Height + ScreenFit.TitleBar <= area.Bottom
        );
        window.Close();
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        // The hit test reads the picture that was drawn last.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void IsInside(Window window, Control control)
    {
        var place = new Rect(control.Bounds.Size).TransformToAABB(
            control.TransformToVisual(window)!.Value
        );
        Assert.True(place.Top >= 0 && place.Bottom <= window.ClientSize.Height, $"{place}");
        // Not behind the buttons either.
        var hit = window.InputHitTest(place.Center) as Visual;
        Assert.True(
            hit is not null && (hit == control || control.IsVisualAncestorOf(hit)),
            $"{hit} is over {control.Name}"
        );
    }
}
