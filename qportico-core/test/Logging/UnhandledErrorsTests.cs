using System.Diagnostics;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Logging;

public sealed class UnhandledErrorsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private string? _end;

    public void Dispose() => _folder.Dispose();

    /// <summary>The runtime would print the message, so the program ends before that.</summary>
    [Fact]
    public async Task Neither_the_file_nor_the_console_has_the_message()
    {
        var logs = _folder.File("logs");
        var start = new ProcessStartInfo(
            TestProgram.Path,
            TestProgram.Arguments("crash", TestProgram.Hidden("flagword"), logs)
        )
        {
            WorkingDirectory = _folder.Path,
        };

        var (code, _, errors) = await ChildProcess.RunAsync(
            start,
            TestContext.Current.CancellationToken
        );

        var file = await File.ReadAllTextAsync(
            Assert.Single(Directory.GetFiles(logs)),
            TestContext.Current.CancellationToken
        );
        Assert.StartsWith("QPortico 1", file, StringComparison.Ordinal);
        Assert.All([file, errors], each =>
        {
            Assert.Contains("System.InvalidOperationException", each, StringComparison.Ordinal);
            Assert.Contains("System.IO.IOException", each, StringComparison.Ordinal);
            Assert.Contains("Crash", each, StringComparison.Ordinal);
            Assert.DoesNotContain("flagword", each, StringComparison.Ordinal);
        });
        Assert.Equal(OperatingSystem.IsWindows() ? WindowsEnd.Code : 6, code);
        // The runtime, which reports to the system, starts its text with other words.
        Assert.StartsWith("System.InvalidOperationException", errors, StringComparison.Ordinal);
    }

    /// <summary>A failure of the start, before the settings are read.</summary>
    [Fact]
    public void Without_a_folder_only_the_console_has_it()
    {
        Errors(null).Handle(new IOException("mock-title"));

        Assert.StartsWith("System.IO.IOException", _end, StringComparison.Ordinal);
        Assert.DoesNotContain("mock-title", _end, StringComparison.Ordinal);
    }

    /// <summary>An exception of a library can fail while it describes itself.</summary>
    [Fact]
    public void An_error_that_fails_to_describe_itself_is_written_too()
    {
        var logs = _folder.File("logs");

        Errors(logs).Handle(new AggregateException(new MuteException()));

        var file = File.ReadAllText(Assert.Single(Directory.GetFiles(logs)));
        Assert.Contains(nameof(MuteException), file, StringComparison.Ordinal);
        Assert.Contains(nameof(MuteException), _end, StringComparison.Ordinal);
    }

    /// <summary>An error that leaves the handler would be reported by the system.</summary>
    [Fact]
    public void A_folder_that_fails_in_any_way_does_not_keep_the_program_from_ending()
    {
        Errors("mock\0folder").Handle(new IOException("mock-title"));

        Assert.StartsWith("System.IO.IOException", _end, StringComparison.Ordinal);
    }

    [Fact]
    public void A_thrown_object_is_named_by_its_type()
    {
        Errors(null).Handle("mock-title");

        Assert.Equal("System.String", _end);
    }

    private UnhandledErrors Errors(string? folder) =>
        new("QPortico 1", OsTraits.Current) { Folder = folder, End = text => _end = text };

#pragma warning disable CA1032, CA1064 // Only these tests use it.
    private sealed class MuteException : Exception
#pragma warning restore CA1032, CA1064
    {
        public override string Message => throw new InvalidOperationException("mock");

        public override string? StackTrace => throw new InvalidOperationException("mock");
    }
}
