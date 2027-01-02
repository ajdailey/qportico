using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Config;
using QPortico.App.Log;
using QPortico.Core.Config;
using QPortico.Core.Util.Os;
using QPortico.Ui.Dialogs;

namespace QPortico.Ui.Tests;

/// <summary>The names a screen reader gets, read through the automation peers as it does.</summary>
public sealed class ScreenReaderTests
{
    private static readonly Dictionary<Type, Func<Window>> _windows = new()
    {
        [typeof(AboutDialog)] = () =>
            new AboutDialog(
                new("1", "mock", "mock", "mock", new("mock", SettingsMode.Requested)),
                "mock",
                _ => { },
                _ => { },
                new UiTasks(new UiActivity(), NullLogger.Instance)
            ),
        [typeof(CloseDialog)] = () => new CloseDialog("mock", _ => { }),
        [typeof(ConnectDialog)] = () =>
            new ConnectDialog(new("", "", ""), [new(null, "mock")], (_, _) => { }),
        [typeof(HostDialog)] = () =>
            new HostDialog(
                new("mock", "mock", "", ""),
                new("mock") { Groups = [new(null, "mock")] }
            ),
        [typeof(PreferencesDialog)] = () =>
            new PreferencesDialog(
                Preferences.Of(new Settings()),
                new MacTraits(),
                _ => null,
                false
            ),
        [typeof(MessageWindow)] = () => new MessageWindow("mock", "mock"),
        [typeof(TextWindow)] = () => new TextWindow("mock", "mock", atEnd: false, _ => { }),
    };

    /// <summary>A new window fails here until it is added.</summary>
    [AvaloniaFact]
    public void No_window_gives_the_mark_of_an_access_key()
    {
        Assert.Equal(
            typeof(MainWindow)
                .Assembly.GetTypes()
                .Where(type => type.IsAssignableTo(typeof(Window)))
                .Select(type => type.Name)
                .Order(StringComparer.Ordinal),
            _windows
                .Keys.Append(typeof(MainWindow))
                .Select(type => type.Name)
                .Order(StringComparer.Ordinal)
        );
        using var fixture = new WindowFixture();
        Check(fixture.Window);
        foreach (var create in _windows.Values)
        {
            var window = create();
            window.Show();
            try
            {
                Check(window);
            }
            finally
            {
                window.Close();
            }
        }

        static void Check(Window window)
        {
            window.UpdateLayout();
            Assert.NotEqual(0, AccessKeys.CheckNames(window));
            var names = Names(ControlAutomationPeer.CreatePeerForElement(window)).ToList();
            Assert.NotEmpty(names);
            Assert.All(names, name => Assert.DoesNotContain('_', name));
        }
    }

    [AvaloniaFact]
    public void A_doubled_underscore_is_read_as_one_and_an_own_name_stays()
    {
        Button[] buttons = [new(), new CheckBox(), new RadioButton(), new HyperlinkButton()];
        var panel = new StackPanel();
        panel.Children.AddRange(buttons);
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            foreach (var button in buttons)
            {
                button.Content = "_Open mock__file";
                Assert.Equal("Open mock_file", Name(button));
                button.Content = "_Close";
                Assert.Equal("Close", Name(button));
                button.Content = new TextBlock { Text = "a_b" };
                Assert.Equal("a_b", Name(button));
                AutomationProperties.SetName(button, "Own_name");
                Assert.Equal("Own_name", Name(button));
            }
        }
        finally
        {
            window.Close();
        }

        static string Name(Control control) =>
            ControlAutomationPeer.CreatePeerForElement(control).GetName();
    }

    private static IEnumerable<string> Names(AutomationPeer peer) =>
        peer.GetChildren().SelectMany(Names).Prepend(peer.GetName());
}
