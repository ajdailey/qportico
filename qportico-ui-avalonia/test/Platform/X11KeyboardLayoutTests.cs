using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Input;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>The keys of an X server of the test, whose layout it changes.</summary>
public sealed class X11KeyboardLayoutTests : IAsyncDisposable
{
    private const uint _digit1 = 10;
    private const uint _a = 38;
    private const uint _bracketLeft = 34;
    private const uint _quote = 48;
    private const uint _m = 58;

    private const int _terminate = 15;

    private readonly CancellationTokenSource _closing = new();
    private Process? _server;
    private Task<string> _errors = Task.FromResult("");
    private string _display = "";
    private X11KeyboardLayout? _layout;
    private Task _following = Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        try
        {
            await _following.WaitAsync(TestSettings.Bound, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // It was still following.
        }
        finally
        {
            await EndAsync();
            _server?.Dispose();
            _closing.Dispose();
        }
    }

    [Fact]
    public async Task It_knows_each_layout_of_the_server_and_a_change_of_them()
    {
        await StartAsync("fr,us");

        Assert.Equal(new KeySigns("&", "1"), Find(_digit1));
        Assert.Equal(new KeySigns(",", "?"), Find(_m));
        Assert.Equal(new KeySigns("q", "Q"), Find(_a));
        // A dead key.
        Assert.Equal("^", Find(_bracketLeft)?.Alone);
        // The second layout, which the event names.
        Assert.Equal(new KeySigns("1", "!"), Find(_digit1, 1));
        Assert.Equal(new KeySigns("a", "A"), Find(_a, 1));
        // The locks and the modifiers held count for nothing.
        Assert.Equal(new KeySigns("&", "1"), Find(_digit1, held: 0xff));

        await SetAsync("de");

        await Wait.Until(() => Find(_quote) == new KeySigns("\u00e4", "\u00c4"));
        Assert.Equal(new KeySigns("1", "!"), Find(_digit1));
    }

    [Fact]
    public async Task It_forgets_the_keys_when_it_is_canceled()
    {
        await StartAsync("fr");

        await _closing.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _following);
        Assert.Null(Find(_digit1));
    }

    [Fact]
    public async Task It_forgets_the_keys_when_the_server_is_gone()
    {
        await StartAsync("fr");
        Assert.SkipUnless(
            NativeLibrary.TryGetExport(
                NativeLibrary.Load("libX11.so.6"),
                "XSetIOErrorExitHandler",
                out _
            ),
            "The library is older than 1.7 and ends the program"
        );

        await EndAsync();

        await _following.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);
        Assert.Null(Find(_digit1));
    }

    [Fact]
    public async Task Without_a_server_nothing_is_known()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Needs the library of X");
        _layout = new X11KeyboardLayout(":64999");

        await _layout.FollowAsync(_closing.Token);

        Assert.Null(Find(_digit1));
    }

    private KeySigns? Find(uint key, ulong group = 0, ulong held = 0) =>
        _layout!.Find(
            new KeyEventArgs
            {
                PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.X11)
                {
                    ScanCode = key,
                    Modifiers = (group << 13) | held,
                },
            }
        );

    private async Task StartAsync(string layout)
    {
        Assert.SkipUnless(
            File.Exists("/usr/bin/Xvfb") && File.Exists("/usr/bin/setxkbmap"),
            "Needs an X server of its own"
        );
        _server = Process.Start(
            new ProcessStartInfo("Xvfb", ["-displayfd", "1", "-nolisten", "tcp", "-noreset"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }
        )!;
        _errors = _server.StandardError.ReadToEndAsync(CancellationToken.None);
        // It writes the number of its display once it is ready, and nothing when it ends before.
        var number = await _server
            .StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken)
            .AsTask()
            .WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);
        Assert.True(number is not null, number ?? await _errors);
        _display = $":{number}";
        await SetAsync(layout);
        _layout = new X11KeyboardLayout(_display);
        _following = Task.Run(() => _layout.FollowAsync(_closing.Token));
        await Wait.Until(() => Find(_a) is not null);
    }

    private async Task SetAsync(string layout) =>
        await ChildTest.OutputAsync("setxkbmap", ["-display", _display, "-layout", layout]);

    /// <summary>Asks the server to end. It then removes its files in the folder of the system.</summary>
    private async Task EndAsync()
    {
        if (_server is null or { HasExited: true })
        {
            return;
        }
        _ = kill(_server.Id, _terminate);
        try
        {
            await _server
                .WaitForExitAsync(CancellationToken.None)
                .WaitAsync(TestSettings.Bound, CancellationToken.None);
        }
        finally
        {
            _server.Kill();
        }
        await _errors;
    }

    [DllImport("libc")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int kill(int process, int signal);
}
