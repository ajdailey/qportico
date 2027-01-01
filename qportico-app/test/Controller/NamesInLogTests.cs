using Microsoft.Extensions.Logging;
using QPortico.App.Cli;
using QPortico.App.Command;
using QPortico.App.Log;
using QPortico.App.View;

namespace QPortico.App.Tests.Controller;

/// <summary>The program knows <c>name:password</c> as soon as somebody types or writes it, for every line of the log.</summary>
public sealed class NamesInLogTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    /// <summary>The dialog refuses some of them, and something can fail before that.</summary>
    [Theory]
    [InlineData("me:flagword@river", "")]
    [InlineData("me:flagword@two words", "")]
    [InlineData("river", "me:flagword")]
    [InlineData("river", " me:flagword ")]
    [InlineData("two words", "me:flagword")]
    public void The_Connect_dialog(string host, string user)
    {
        _scene.View.Choose(CommandId.Connect);
        _scene.View.Submit!(new ConnectForm(host, user, ""));

        CheckHidden();
    }

    [Theory]
    [InlineData("me:flagword@river")]
    [InlineData("me:flagword@two words")]
    [InlineData("ssh://me:flagword@river")]
    [InlineData("--me:flagword@river")]
    public void The_command_line(string argument)
    {
        var parsed = CommandLine.Parse([argument], _scene.Services.App.Names);

        Assert.DoesNotContain("flagword", parsed.Error ?? "", StringComparison.Ordinal);
        CheckHidden();
    }

    [Theory]
    [InlineData("User me:flagword")]
    [InlineData("User \"me:flagword\"")]
    [InlineData("ProxyJump me:flagword@lake")]
    [InlineData("ProxyJump river,ssh://me:flagword@lake")]
    [InlineData("User me:flagword", "Port none")]
    [InlineData("ProxyJump me:flagword@lake", "Port none")]
    [InlineData("User me:%n")]
    [InlineData("User me:%n", "HostKeyAlias a/b")]
    [InlineData("ProxyJump me:%n@lake")]
    [InlineData("ProxyJump me:%n@a/b")]
    public void A_configuration_file(params string[] lines)
    {
        _scene.Services.Config.User(["Host flagword", .. lines]);
        _scene.Open("flagword");

        _scene.Until(() => _scene.Services.App.Names.Apply("me:flagword") == "...");
    }

    [Fact]
    public void The_trail_of_the_watchdog()
    {
        var app = _scene.Services.App;
        app.Names.Add("me:flagword");
        using var stop = new CancellationTokenSource();
        var watchdog = new EventLoopWatchdog(
            _scene.Services.Ui,
            app.Activity,
            app.Logs.CreateLogger<EventLoopWatchdog>(),
            EventLoopWatchdog.DefaultInterval,
            TimeSpan.FromMilliseconds(1)
        );

        app.Activity.Run("open me:flagword", () =>
        {
            Assert.True(watchdog.Start(app.Workers));
            Assert.True(
                SpinWait.SpinUntil(() => app.Recent.Snapshot().Count > 0, TestSettings.Bound)
            );
        });

        Assert.Contains("in open ... (", app.Recent.Snapshot()[0], StringComparison.Ordinal);
    }

    /// <summary>Another class of the program writes the name.</summary>
    private void CheckHidden()
    {
        var app = _scene.Services.App;
        app.Logs.CreateLogger("Mock").LogWarning(new IOException("for me:flagword"), "me:flagword");

        var line = app.Recent.Snapshot()[^1];
        Assert.EndsWith("...", line, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", line, StringComparison.Ordinal);
    }
}
