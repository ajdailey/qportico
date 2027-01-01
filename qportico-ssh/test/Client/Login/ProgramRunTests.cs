using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A login through a program that does not lead to a host.</summary>
public sealed class ProgramRunTests : IAsyncLifetime
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();
    private readonly CountingTraits _os = new();
    private readonly TestWorkers _workers;

    public ProgramRunTests() => _workers = new TestWorkers(_log);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <summary>After every test, passed or failed: no program, no worker and no file in use.</summary>
    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
        _os.CheckGone();
    }

    private SshTarget Target(params string[] what) =>
        new("river.example", "me")
        {
            KnownHosts = [_folder.File("known_hosts")],
            Credentials = [new SshPasswordCredential()],
            Timeout = TestSettings.Bound,
            Route = Program(_folder, what),
        };

    internal static SshProgram Program(TemporaryFolder folder, params string[] what) =>
        new(TestProgram.Path, TestProgram.Arguments(what))
        {
            Folder = folder.Path,
            Environment = TestProgram.Variables(folder.Path),
            Line = "mock flagword",
            Source = new ConfigSource("mock", 7, IsSystem: false),
        };

    private Task<OpenLogin> LogIn(
        SshTarget target,
        Questions? questions = null,
        TimeProvider? time = null,
        CancellationToken cancel = default
    ) =>
        new LoginAttempt(
            target,
            questions ?? new Questions(),
            new LoginParts(_workers.Workers, _log) { Os = _os, Time = time ?? TimeProvider.System }
        ).RunAsync(cancel);

    private Task<SshException> Fail(SshTarget target, Questions? questions = null) =>
        Assert.ThrowsAsync<SshException>(() =>
            LogIn(target, questions, cancel: TestContext.Current.CancellationToken).Bounded()
        );

    /// <summary>Waits for the number that the program writes as an error.</summary>
    private Task UntilReady() =>
        Wait.Until(() =>
            _log.Lines.Any(line => line.Contains("wrote: ", StringComparison.Ordinal))
        );

    [Fact]
    public async Task Nothing_starts_before_the_answer_or_after_a_no()
    {
        var questions = new Questions
        {
            AllowProgram = _ =>
            {
                Assert.Empty(_os.Programs);
                return Task.FromResult(false);
            },
        };

        var failure = await Fail(Target("exit", "0"), questions);

        Assert.Equal(SshFailure.ProgramNotAllowed, failure.Failure);
        Assert.Equal(["program ProxyCommand from line 7"], questions.Asked);
        Assert.Empty(_os.Programs);
    }

    [Fact]
    public async Task A_cancel_during_the_question_starts_nothing()
    {
        using var cancel = new CancellationTokenSource();
        var questions = new Questions
        {
            AllowProgram = async stop =>
            {
                await cancel.CancelAsync();
                await Task.Delay(Timeout.Infinite, stop);
                return true;
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LogIn(Target("exit", "0"), questions, cancel: cancel.Token).Bounded()
        );

        Assert.Empty(_os.Programs);
    }

    /// <summary>An answer can arrive together with the cancel.</summary>
    [Fact]
    public async Task A_yes_after_the_cancel_starts_nothing()
    {
        using var cancel = new CancellationTokenSource();
        var questions = new Questions
        {
            AllowProgram = _ =>
            {
                cancel.Cancel();
                return Task.FromResult(true);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LogIn(Target("exit", "0"), questions, cancel: cancel.Token).Bounded()
        );

        Assert.Empty(_os.Programs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task A_program_that_ends_is_the_reason_with_its_code_and_errors(int code)
    {
        var failure = await Fail(
            Target(
                "exit",
                code.ToString(CultureInfo.InvariantCulture),
                TestProgram.Hidden("no\u001b route\nsecond")
            )
        );

        Assert.Equal(SshFailure.ProgramEnded, failure.Failure);
        Assert.Equal(code, failure.ProgramExit!.Status);
        Assert.Equal("no\u001b route\nsecond", failure.ProgramErrors);
        Assert.Contains("The ProxyCommand from line 7 wrote: no_ route", _log.Lines);
        Assert.Contains("The ProxyCommand from line 7 wrote: second", _log.Lines);
        Assert.DoesNotContain(_log.Lines, line =>
            line.Contains("flagword", StringComparison.Ordinal)
        );
        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
    }

    /// <summary>An argument can hold a password.</summary>
    [Theory]
    [InlineData("mock --password flagword", "line 1: `mock --password flagword'", "line 1: `...'")]
    [InlineData("--login=alice:flagword", "bad password: flagword", "bad password: ...")]
    [InlineData(
        "flagword",
        "river.example:22 refused me: flagword",
        "river.example:22 refused me: ..."
    )]
    public async Task An_argument_that_the_errors_repeat_is_left_out(
        string argument,
        string line,
        string shown
    )
    {
        var target = Target("exit", "2", TestProgram.Hidden($"{line}\nsecond"));
        var route = (SshProgram)target.Route!;

        // The program takes no notice of the argument at the end.
        var failure = await Fail(
            target with
            {
                Route = route with { Arguments = [.. route.Arguments, argument] },
            }
        );

        Assert.Equal($"{shown}\nsecond", failure.ProgramErrors);
        Assert.Contains($"The ProxyCommand from line 7 wrote: {shown}", _log.Lines);
        Assert.DoesNotContain(_log.Lines, line =>
            line.Contains("flagword", StringComparison.Ordinal)
        );
    }

    /// <summary>More than a pipe holds, so it would wait forever if nobody read them.</summary>
    [Fact]
    public async Task Errors_without_end_are_read_and_bounded()
    {
        var failure = await Fail(Target("errors", "20000"));

        Assert.Equal(4, failure.ProgramExit!.Status);
        Assert.Equal(ProgramErrors.Longest, failure.ProgramErrors!.Length);
        Assert.StartsWith("...", failure.ProgramErrors, StringComparison.Ordinal);
        Assert.EndsWith("mock error 19999", failure.ProgramErrors, StringComparison.Ordinal);
        Assert.Equal(
            100,
            _log.Lines.Count(line => line.Contains("wrote: ", StringComparison.Ordinal))
        );
    }

    [Fact]
    public async Task A_program_that_does_not_start_is_the_reason()
    {
        var target = Target("exit", "0");
        var route = (SshProgram)target.Route! with { Folder = _folder.File("missing") };

        var failure = await Fail(target with { Route = route });

        Assert.Equal(SshFailure.ProgramNotStarted, failure.Failure);
        Assert.DoesNotContain("flagword", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_time_of_the_login_ends_a_program_that_says_nothing()
    {
        var failure = await Fail(Target("deaf") with { Timeout = TimeSpan.FromMilliseconds(300) });

        Assert.Equal(SshFailure.TimedOut, failure.Failure);
        Assert.Single(_os.Programs);
    }

    /// <summary>The clock starts again when the user has answered.</summary>
    [Fact]
    public async Task The_time_of_the_login_does_not_run_during_the_question()
    {
        var time = new ManualTime();
        var questions = new Questions
        {
            AllowProgram = _ =>
            {
                time.Advance(TimeSpan.FromHours(1));
                return Task.FromResult(true);
            },
        };

        var login = LogIn(
            Target("exit", "3"),
            questions,
            time,
            TestContext.Current.CancellationToken
        );
        // The program ends by itself, so the reason is its end and not the time.
        var failure = await Assert.ThrowsAsync<SshException>(() => login.Bounded());

        Assert.Equal((SshFailure.ProgramEnded, 3), (failure.Failure, failure.ProgramExit!.Status));
    }

    [Theory]
    [InlineData("deaf")]
    [InlineData("stubborn")]
    [InlineData("stubborn-parent")]
    public async Task A_cancel_ends_the_program(string what)
    {
        using var cancel = new CancellationTokenSource();
        var login = LogIn(Target(what, "errors"), cancel: cancel.Token);
        await UntilReady();

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.Bounded());
        Assert.True(Assert.Single(_os.Programs).Ended.IsCompleted);
    }

    /// <summary>It would hold the output open, so that the end never came.</summary>
    [Fact]
    public async Task A_child_that_is_left_behind_does_not_hold_the_login_up()
    {
        var failure = await Fail(Target("parent", "deaf"));

        Assert.Equal(SshFailure.ProgramEnded, failure.Failure);
        Assert.Equal(5, failure.ProgramExit!.Status);
    }

    /// <summary>A daemon is out of reach, and has the pipes of the program that started it.</summary>
    [Fact]
    public async Task A_daemon_that_holds_the_pipes_does_not_hold_the_login_up()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has setsid.");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        var target = Target("parent", "setsid", "relay", port);

        var login = Fail(target);
        // The daemon ends with this connection.
        using var daemon = await listener
            .AcceptTcpClientAsync(TestContext.Current.CancellationToken)
            .AsTask()
            .Bounded();
        var failure = await login;

        Assert.Equal((SshFailure.ProgramEnded, 5), (failure.Failure, failure.ProgramExit!.Status));
    }

    [Fact]
    public async Task The_end_of_the_workers_ends_the_program_within_their_bound()
    {
        using var cancel = new CancellationTokenSource();
        var login = LogIn(Target("stubborn", "errors"), cancel: cancel.Token);
        await UntilReady();
        var since = Stopwatch.GetTimestamp();

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.Bounded());
        await _workers.IdleAsync();

        // The bound of the close is the contract.
        Assert.True(Stopwatch.GetElapsedTime(since) < Core.Concurrency.Workers.CloseBound);
    }
}

/// <summary>Notes the programs that start.</summary>
internal sealed class CountingTraits : PassThroughTraits
{
    internal System.Collections.Concurrent.ConcurrentQueue<LocalProgram> Programs { get; } = [];

    /// <summary>Checks that every program has ended and its pipes are closed.</summary>
    internal void CheckGone() => Assert.All(Programs, program =>
        {
            Assert.True(program.Ended.IsCompleted);
            Assert.Throws<ObjectDisposedException>(() => program.Input.WriteByte(1));
            Assert.Throws<ObjectDisposedException>(() => program.Output.ReadByte());
            Assert.Throws<ObjectDisposedException>(() => program.Errors.ReadByte());
        });

    public override LocalProgram StartProgram(ProgramStart start)
    {
        var program = base.StartProgram(start);
        Programs.Enqueue(program);
        return program;
    }
}
