using System.Diagnostics;
using System.Globalization;
using System.Text;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

/// <summary>What a program that the system starts gets, and how it ends.</summary>
public sealed class LocalProgramTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private LocalProgram Start(params string[] what) =>
        OsTraits.Current.StartProgram(
            new ProgramStart(
                TestProgram.Path,
                TestProgram.Arguments(what),
                _folder.Path,
                TestProgram.Variables(_folder.Path, ("MOCK", "a=b\nc \u00e9"))
            )
        );

    private static async Task<string[]> Texts(Stream output)
    {
        using var reader = new StreamReader(output, Encoding.UTF8, leaveOpen: true);
        var text = await reader.ReadToEndAsync(TestContext.Current.CancellationToken).Bounded();
        return text.Split('\0')[..^1];
    }

    /// <summary>Reads the number that a program prints first.</summary>
    private static async Task<int> Number(LocalProgram program)
    {
        var text = new StringBuilder();
        var letter = new byte[1];
        while (await program.Output.ReadAsync(letter).AsTask().Bounded() == 1 && letter[0] != 0)
        {
            text.Append((char)letter[0]);
        }
        return int.Parse(text.ToString(), CultureInfo.InvariantCulture);
    }

    /// <summary>Whether a program runs. One that has ended and waits to be freed counts as running.</summary>
    private static bool Runs(int number)
    {
        try
        {
            using var process = Process.GetProcessById(number);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            // No process has the number.
            return false;
        }
    }

    [Fact]
    public async Task Every_argument_arrives_as_it_is()
    {
        string[] arguments =
        [
            "",
            @"C:\my folder\",
            "a b",
            "\"",
            "a\\\"b\\\\",
            "\\",
            "'",
            "$(touch flagword)",
            "a;b|c&d>e",
            "%PATH%",
            "line\nend",
            "-x",
            "*",
            "\u00e9\ud83d\ude00",
        ];
        await using var program = Start(["arguments", .. arguments]);

        Assert.Equal(arguments, await Texts(program.Output));
        Assert.Equal(0, (await program.Ended.Bounded())!.Status);
        Assert.Empty(Directory.GetFiles(_folder.Path, "flagword"));
    }

    [Fact]
    public async Task It_gets_the_environment_that_is_given_and_no_other()
    {
        await using var program = Start("environment");

        var given = TestProgram
            .Variables(_folder.Path, ("MOCK", "a=b\nc \u00e9"))
            .Select(each => $"{each.Key}={each.Value}");
        Assert.Equal(
            given.Order(StringComparer.Ordinal),
            (await Texts(program.Output))
                .Where(each => !IsAddedBySystem(each))
                .Order(StringComparer.Ordinal)
        );
    }

    /// <summary>macOS adds the first inside the program that has started, Windows on ARM the second.</summary>
    private static bool IsAddedBySystem(string variable) =>
        OperatingSystem.IsMacOS()
            ? variable.StartsWith("__CF_USER_TEXT_ENCODING=", StringComparison.Ordinal)
            : OperatingSystem.IsWindows()
                && variable.StartsWith("PROCESSOR_ARCHITECTURE=", StringComparison.Ordinal);

    [Fact]
    public async Task It_starts_in_the_folder_that_is_given()
    {
        await File.WriteAllTextAsync(
            _folder.File("mark"),
            "",
            TestContext.Current.CancellationToken
        );
        await using var program = Start("folder");

        var folder = Assert.Single(await Texts(program.Output));
        // The temporary folder of macOS is behind a link, so the name can differ.
        Assert.True(File.Exists(Path.Combine(folder, "mark")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(255)]
    public async Task Its_exit_code_and_errors_arrive(int code)
    {
        await using var program = Start(
            "exit",
            code.ToString(CultureInfo.InvariantCulture),
            TestProgram.Hidden("mock reason")
        );
        using var errors = new StreamReader(program.Errors);

        Assert.Equal(
            "mock reason",
            await errors.ReadToEndAsync(TestContext.Current.CancellationToken).Bounded()
        );
        var exit = await program.Ended.Bounded();
        Assert.Equal((code, null), (exit!.Status, exit.Signal));
    }

    [Fact]
    public async Task Dispose_ends_a_program_that_never_reads()
    {
        var program = Start("deaf", "output");
        var number = await Number(program);

        await program.DisposeAsync();

        await program.Ended.Bounded();
        Assert.False(Runs(number));
        Assert.Throws<ObjectDisposedException>(() => program.Input.WriteByte(1));
    }

    [Fact]
    public async Task A_program_that_ignores_the_request_is_killed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such request.");
        await using var program = Start("stubborn", "output");
        var number = await Number(program);

        await program.EndAsync();

        // On a busy computer the news of the end can come after the wait of EndAsync.
        Assert.Equal("KILL", (await program.Ended.Bounded())!.Signal);
        Assert.True(await program.EndAsync());
        Assert.False(Runs(number));
    }

    [Fact]
    public async Task A_child_does_not_outlive_the_program_that_started_it()
    {
        await using var program = Start("parent", "deaf", "output");

        Assert.Equal(5, (await program.Ended.Bounded())!.Status);

        // The end of the output: nobody holds the pipe any longer, so the child ends. It closes its files first.
        var left = await Texts(program.Output);
        foreach (var number in left)
        {
            await Wait.Until(() => !Runs(int.Parse(number, CultureInfo.InvariantCulture)));
        }
    }

    [Fact]
    public async Task Stop_ends_a_child_too()
    {
        await using var program = Start("stubborn-parent", "output");
        var child = await Number(program);

        await program.EndAsync();
        await program.Ended.Bounded();

        if (OperatingSystem.IsWindows())
        {
            // At once: a child that is still ending holds the folder.
            Assert.False(Runs(child));
        }
        await Wait.Until(() => !Runs(child));
    }

    /// <summary>Another program can hold a file, a socket or the display that it should not reach.</summary>
    [Fact]
    public async Task It_has_no_handle_but_its_pipes_and_no_terminal()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux lists them.");
        // Without the mark for a start, as a library can leave one.
        await using var inherited = new System.IO.Pipes.AnonymousPipeServerStream(
            System.IO.Pipes.PipeDirection.Out,
            HandleInheritability.Inheritable
        );
        await using var program = OsTraits.Current.StartProgram(
            new ProgramStart("/bin/sleep", ["1000"], _folder.Path, new Dictionary<string, string>())
        );
        var number = Assert.Single(Sleepers());

        // The start has ended once the program is the one asked for.
        await Wait.Until(() =>
            File.ReadAllText($"/proc/{number}/comm").StartsWith("sleep", StringComparison.Ordinal)
        );
        var open = Directory.GetFiles($"/proc/{number}/fd").Select(Path.GetFileName).Order();
        var state = (
            await File.ReadAllTextAsync(
                $"/proc/{number}/stat",
                TestContext.Current.CancellationToken
            )
        ).Split(' ');

        Assert.Equal(["0", "1", "2"], open);
        // Its group, its session, and no terminal.
        Assert.Equal([number, number, "0"], state[4..7]);
    }

    /// <summary>The signals it ignores and holds back would otherwise be those of the runtime.</summary>
    [Fact]
    public async Task It_starts_with_the_usual_signals()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux lists them.");
        await using var program = OsTraits.Current.StartProgram(
            new ProgramStart(
                "/bin/cat",
                ["/proc/self/status"],
                _folder.Path,
                new Dictionary<string, string>()
            )
        );
        using var output = new StreamReader(program.Output);
        var text = await output.ReadToEndAsync(TestContext.Current.CancellationToken).Bounded();

        Assert.Contains("SigBlk:\t0000000000000000", text, StringComparison.Ordinal);
        Assert.Contains("SigIgn:\t0000000000000000", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_start_that_fails_leaves_nothing()
    {
        var before = Children();
        foreach (
            var (path, folder) in new[] { ("missing", _folder.Path), (TestProgram.Path, "gone") }
        )
        {
            var start = new ProgramStart(
                _folder.File(path),
                ["flagword"],
                Path.Combine(_folder.Path, folder),
                TestProgram.Variables(_folder.Path)
            );
            var failure = Assert.Throws<IOException>(() => OsTraits.Current.StartProgram(start));
            Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("flagword", start.ToString(), StringComparison.Ordinal);
        }
        // Other classes start programs meanwhile. Theirs go; one that a start has left stays, ended.
        var left = Children().Except(before).ToList();
        await Wait.Until(() => !left.Intersect(Children()).Any());
    }

    /// <summary>The system would cut the argument there, so that another one starts than the user saw.</summary>
    [Fact]
    public void A_null_character_starts_nothing() =>
        Assert.Throws<IOException>(() => Start("arguments", "a\0b"));

    [Fact]
    public async Task Many_programs_at_once_each_have_their_own_end()
    {
        var programs = Enumerable
            .Range(0, 20)
            .Select(code => Start("exit", code.ToString(CultureInfo.InvariantCulture)))
            .ToArray();
        try
        {
            var ends = await Task.WhenAll(programs.Select(each => each.Ended)).Bounded();

            Assert.Equal(Enumerable.Range(0, 20), ends.Select(each => each!.Status));
        }
        finally
        {
            foreach (var program in programs)
            {
                await program.DisposeAsync();
            }
        }
    }

    private static List<string> Children() =>
        OperatingSystem.IsLinux() ? [.. Processes(_ => true)] : [];

    /// <summary>The numbers of the programs that this test has started, ended ones included.</summary>
    private static IEnumerable<string> Sleepers() =>
        Processes(line => line.Contains("1000", StringComparison.Ordinal));

    private static IEnumerable<string> Processes(Func<string, bool> isMeant) =>
        from folder in Directory.GetDirectories("/proc")
        let number = Path.GetFileName(folder)
        where number.All(char.IsAsciiDigit)
        let state = Read(folder, "stat")
        where
            state.Length > 0
            && state[(state.LastIndexOf(')') + 2)..].Split(' ')[1] == $"{Environment.ProcessId}"
        where isMeant(Read(folder, "cmdline"))
        select number;

    private static string Read(string folder, string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(folder, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It has ended meanwhile, or is another account's.
            return "";
        }
    }
}
