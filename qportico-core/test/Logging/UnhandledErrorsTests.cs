using System.Diagnostics;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Logging;

public sealed class UnhandledErrorsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly SecretNames _names = new();
    private string? _end;

    public void Dispose() => _folder.Dispose();

    /// <summary>The runtime would print the error as it is, so the program ends before that.</summary>
    [Fact]
    public async Task Neither_the_file_nor_the_console_has_the_name()
    {
        var logs = _folder.File("logs");
        var start = new ProcessStartInfo(
            TestProgram.Path,
            TestProgram.Arguments("crash", TestProgram.Hidden("me:flagword"), logs)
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
        Assert.All([file, errors], text =>
        {
            Assert.Contains("No /x/..._key", text, StringComparison.Ordinal);
            Assert.DoesNotContain("flagword", text, StringComparison.Ordinal);
        });
        Assert.Equal(6, code);
    }

    /// <summary>The runtime then prints it, and the system gets the usual end.</summary>
    [Fact]
    public void An_error_without_a_name_ends_the_program_as_usual()
    {
        _names.Add("me:flagword");

        var file = Handle(Errors(), new IOException("mock"));

        Assert.Contains("IOException: mock", file, StringComparison.Ordinal);
        Assert.Null(_end);
    }

    [Fact]
    public void A_name_at_the_cut_is_hidden()
    {
        _names.Add("me:flagword");
        var error = new string('x', CrashLog.LongestError - 5) + "me:flagword";

        var file = Handle(Errors(), error);

        Assert.DoesNotContain("me:", file, StringComparison.Ordinal);
    }

    /// <summary>The kinds of the errors and their places stay.</summary>
    [Fact]
    public void Without_the_mask_the_texts_of_the_errors_are_left_out()
    {
        var errors = new UnhandledErrors("QPortico 1", OsTraits.Current, _ =>
            throw new InsufficientMemoryException("mock")
        )
        {
            End = text => _end = text,
        };
        var cause = new AggregateException(new TimeoutException("me:flagword"), Thrown());

        var file = Handle(errors, new IOException("for me:flagword", cause));

        Assert.All([file, _end!], text =>
        {
            Assert.DoesNotContain("flagword", text, StringComparison.Ordinal);
            Assert.Contains(typeof(IOException).FullName!, text, StringComparison.Ordinal);
            Assert.Contains(typeof(TimeoutException).FullName!, text, StringComparison.Ordinal);
            Assert.Contains(nameof(Thrown), text, StringComparison.Ordinal);
        });
    }

    /// <summary>An exception of a library can fail while it describes itself.</summary>
    [Fact]
    public void An_error_without_a_text_is_written_too() =>
        Assert.Contains(
            nameof(MuteException),
            Handle(Errors(), new MuteException()),
            StringComparison.Ordinal
        );

    [Fact]
    public void Before_the_folder_is_known_the_name_is_hidden_on_the_console()
    {
        _names.Add("me:flagword");

        Errors().Handle(new IOException("for me:flagword\u001b"));

        Assert.EndsWith("for ..._", _end, StringComparison.Ordinal);
    }

    private static InvalidOperationException Thrown()
    {
        try
        {
            throw new InvalidOperationException("me:flagword");
        }
        catch (InvalidOperationException e)
        {
            return e;
        }
    }

    private UnhandledErrors Errors() =>
        new("QPortico 1", OsTraits.Current, _names) { End = text => _end = text };

    private string Handle(UnhandledErrors errors, object error)
    {
        errors.Folder = _folder.File("logs");
        errors.Handle(error);
        return File.ReadAllText(Assert.Single(Directory.GetFiles(errors.Folder)));
    }

#pragma warning disable CA1032, CA1064 // Only these tests use it.
    private sealed class MuteException : Exception
#pragma warning restore CA1032, CA1064
    {
        public override string Message => throw new InvalidOperationException("mock");

        public override string? StackTrace => throw new InvalidOperationException("mock");
    }
}
