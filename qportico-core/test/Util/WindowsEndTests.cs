using System.Diagnostics;
using System.Text;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

public sealed class WindowsEndTests
{
    [Fact]
    public void A_text_is_sent_whole_as_long_as_it_is_taken()
    {
        var text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500)));
        var sent = new List<byte>();

        WindowsEnd.SendParts(text, part =>
        {
            sent.AddRange(part);
            return part.Length;
        });

        Assert.Equal(text, sent);
    }

    /// <summary>A pipe that nobody reads takes a part of it, then nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void The_first_part_that_is_not_taken_whole_is_the_last(int taken)
    {
        var parts = 0;

        WindowsEnd.SendParts(new byte[5000], part => ++parts < 3 ? part.Length : taken);

        Assert.Equal(3, parts);
    }

    /// <summary>
    /// A text longer than the room in the pipe would otherwise keep the program from ending. The change to a pipe that
    /// does not wait is refused while it holds unread text.
    /// </summary>
    [Theory]
    [InlineData("1000000", 0)]
    [InlineData("1000000", 4000)]
    [InlineData("200", 4000)]
    public async Task It_ends_also_when_nobody_reads_its_errors(string length, int unread)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Ends a program of Windows.");
        using var folder = new TemporaryFolder();
        var earlier = new string('e', unread);
        var start = new ProcessStartInfo(
            TestProgram.Path,
            TestProgram.Arguments("end", length, earlier)
        )
        {
            WorkingDirectory = folder.Path,
            RedirectStandardError = true,
        };
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        using var process = Process.Start(start)!;
        try
        {
            await process
                .WaitForExitAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TestSettings.ProcessBound, TestContext.Current.CancellationToken);

            Assert.Equal(WindowsEnd.Code, process.ExitCode);
            Assert.StartsWith(
                unread == 0 ? "mmm" : earlier,
                await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken),
                StringComparison.Ordinal
            );
        }
        finally
        {
            process.Kill(entireProcessTree: true);
        }
    }
}
