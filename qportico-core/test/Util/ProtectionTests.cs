using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

/// <summary>What the program asks of the system before the first password.</summary>
public sealed class ProtectionTests
{
    /// <summary>Runs only when named, as the limit stays for the process and what it starts.</summary>
    [Fact(Explicit = true)]
    public async Task Keeps_out()
    {
        Assert.Null(OsTraits.Current.KeepOutOfDumps());
        if (OperatingSystem.IsLinux())
        {
            var line = (await File.ReadAllLinesAsync("/proc/self/limits", Cancel)).Single(each =>
                each.StartsWith("Max core file size", StringComparison.Ordinal)
            );
            // At 0 the kernel still hands the memory to a crash service, at 1 it does not.
            Assert.Equal("1", line["Max core file size".Length..].TrimStart().Split(' ')[0]);
        }
        else if (OperatingSystem.IsMacOS())
        {
            Assert.Equal("0", (await ChildTest.OutputAsync("/bin/sh", ["-c", "ulimit -c"])).Trim());
        }
        // A second call is no failure.
        Assert.Null(OsTraits.Current.KeepOutOfDumps());
    }

    [Fact]
    public async Task The_memory_is_kept_out_of_core_files()
    {
        var (code, text) = await ChildTest.RunAsync(typeof(ProtectionTests), nameof(Keeps_out));

        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
    }

    /// <summary>Runs only when named, as the limit stays for the process and what it starts.</summary>
    [Fact(Explicit = true)]
    public async Task Starts_a_program()
    {
        const int core = 4;
        Assert.Equal(0, UnixCalls.GetLimit(core, out var limit));
        limit.Current = Math.Min(limit.Most, 4096);
        Assert.Equal(0, UnixCalls.SetLimit(core, in limit));
        // Shells count in units of 512 or 1024 bytes.
        var usual = await ChildTest.OutputAsync("/bin/sh", ["-c", "ulimit -c"]);
        Assert.Null(OsTraits.Current.KeepOutOfDumps());
        Assert.Equal(0, UnixCalls.GetLimit(core, out var own));

        for (var i = 0; i < 2; i++)
        {
            await using var program = OsTraits.Current.StartProgram(
                new ProgramStart(
                    "/bin/sh",
                    ["-c", "ulimit -c"],
                    "/",
                    new Dictionary<string, string>()
                )
            );
            using var output = new StreamReader(program.Output);
            var text = await output.ReadToEndAsync(Cancel);

            Assert.Equal(usual, text);
            Assert.Equal(0, UnixCalls.GetLimit(core, out var after));
            Assert.Equal(own, after);
        }
    }

    /// <summary>A crash of the user's own program stays as the account wants it.</summary>
    [Fact]
    public async Task A_program_of_the_user_gets_the_limit_from_before()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such limit");

        var (code, text) = await ChildTest.RunAsync(
            typeof(ProtectionTests),
            nameof(Starts_a_program)
        );

        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unix:path=/run/mock", null)]
    [InlineData("unix:path=/run/mock;unix:abstract=mock", null)]
    [InlineData("disabled:", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("tcp:host=mock.invalid,port=1", "disabled:")]
    [InlineData("nonce-tcp:host=mock.invalid;unix:path=/run/mock", "unix:path=/run/mock")]
    [InlineData("unix:path=/run/mock;tcp:host=mock.invalid", "unix:path=/run/mock")]
    [InlineData("unixexec:path=ssh,argv1=mock.invalid", "disabled:")]
    public void A_bus_on_another_computer_is_taken_out_of_the_environment(
        string? value,
        string? expected
    )
    {
        foreach (
            var name in new[]
            {
                "DBUS_SESSION_BUS_ADDRESS",
                "DBUS_SYSTEM_BUS_ADDRESS",
                "AT_SPI_BUS_ADDRESS",
            }
        )
        {
            var written = new List<(string, string)>();

            var changed = LocalBus.Refuse(
                each => each == name ? value : null,
                (each, to) => written.Add((each, to))
            );

            Assert.Equal(expected is null ? [] : [(name, expected)], written);
            Assert.Equal(expected is null ? [] : [name], changed);
        }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
}
