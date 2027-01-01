using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

/// <summary>Shells and commands.</summary>
public abstract class ProgramContract(Subject subject) : SshContract(subject)
{
    [Fact]
    public async Task A_shell_has_a_terminal_and_ends_with_a_status()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var shell = await connection.OpenShellAsync(
            "xterm-256color",
            new TerminalSize(80, 24),
            CancellationToken.None
        );

        await shell.ReadUntilAsync("xterm-256color 80x24\n");
        shell.Resize(new TerminalSize(132, 43));
        await shell.ReadUntilAsync("132x43\n");
        await shell.WriteAsync("typed");
        await shell.ReadUntilAsync("typed");
        await shell.WriteAsync("exit");

        Assert.Equal(0, await shell.ReadAsync(new byte[1], CancellationToken.None));
        Assert.Equal(new ProgramExit(7), await shell.WaitForExitAsync(CancellationToken.None));
        Assert.Equal(0, await shell.ReadAsync(new byte[1], CancellationToken.None));
        shell.Resize(new TerminalSize(80, 24));
        await Assert.ThrowsAnyAsync<IOException>(() => shell.WriteAsync("late").AsTask());
    }

    [Fact]
    public async Task A_start_command_runs_in_the_terminal_with_the_variables()
    {
        await using var host = CreateHost();
        await using var connection = await Connector.ConnectAsync(
            Target(host, new SshPasswordCredential()) with
            {
                StartCommand = "env",
                Variables = [new("LANG", "de_DE.ISO-8859-1"), new("MOCK", "a b")],
            },
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );
        await using var shell = await connection.OpenShellAsync(
            "xterm-256color",
            new TerminalSize(80, 24),
            CancellationToken.None
        );

        // The variables come in any order.
        var text = await shell.ReadUntilAsync("MOCK=a b\n");
        if (!text.Contains("LANG=", StringComparison.Ordinal))
        {
            text += await shell.ReadUntilAsync("LANG=de_DE.UTF-8\n");
        }
        Assert.StartsWith("xterm-256color 80x24\n", text, StringComparison.Ordinal);
        Assert.Contains("LANG=de_DE.UTF-8\n", text, StringComparison.Ordinal);
        Assert.Equal(new ProgramExit(0), await shell.WaitForExitAsync(CancellationToken.None));
        // A command has the variables too, and no terminal.
        var output = await connection.RunAsync("env");
        Assert.Equal(["LANG=de_DE.UTF-8", "MOCK=a b"], output.TrimEnd().Split('\n').Order());
    }

    [Fact]
    public async Task The_host_learns_the_size_in_pixels()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var size = new TerminalSize(80, 24);
        await using var shell = await connection.OpenShellAsync(
            "a",
            size,
            new CellPixels(10, 20),
            CancellationToken.None
        );
        await shell.ReadUntilAsync("a 80x24\n");

        shell.Resize(new TerminalSize(999, 999), new CellPixels(256, 256));
        await shell.ReadUntilAsync("999x999\n");
        shell.Resize(size);
        await shell.ReadUntilAsync("80x24\n");

        (uint, uint)[] expected = [(800, 480), (65_535, 65_535), (0, 0)];
        Assert.Equal(expected, host.Programs.Single().Pixels);
    }

    [Fact]
    public async Task Closing_one_program_leaves_the_others_open()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var size = new TerminalSize(80, 24);
        await using var first = await connection.OpenShellAsync("a", size, CancellationToken.None);
        await using var second = await connection.OpenShellAsync("b", size, CancellationToken.None);
        await first.ReadUntilAsync("a 80x24");
        await second.ReadUntilAsync("b 80x24");

        await first.DisposeAsync();
        await host.Programs.First().Closed.Bounded();

        Assert.Equal("text", await connection.RunAsync("print text"));
        await second.WriteAsync("still here");
        await second.ReadUntilAsync("still here");
        first.Resize(size);
        await Assert.ThrowsAnyAsync<IOException>(() => first.WriteAsync("late").AsTask());
        await Assert.ThrowsAnyAsync<IOException>(() =>
            first.ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );
    }

    [Fact]
    public async Task Error_text_is_told_apart()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(
            "both",
            CancellationToken.None
        );

        var (output, error) = await command.ReadToEndAsync();

        Assert.Equal(("out", "error"), (Text(output), Text(error)));
        Assert.Equal(new ProgramExit(0), await command.WaitForExitAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("exit 0", 0, null)]
    [InlineData("exit 255", 255, null)]
    [InlineData("signal TERM", 143, "TERM")]
    public async Task The_way_a_command_stops_is_reported(string line, int status, string? signal)
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(line, CancellationToken.None);

        Assert.Equal(
            new ProgramExit(status, signal),
            await command.WaitForExitAsync(CancellationToken.None).Bounded()
        );
    }

    [Fact]
    public async Task A_missing_status_is_null()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(
            "vanish",
            CancellationToken.None
        );

        Assert.Null(await command.WaitForExitAsync(CancellationToken.None).Bounded());
    }

    [Fact]
    public async Task Input_reaches_the_command_in_order_and_ends()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync("cat", CancellationToken.None);
        var reading = command.ReadToEndAsync();

        await command.WriteAsync("one "u8.ToArray(), CancellationToken.None);
        await command.WriteAsync("two"u8.ToArray(), CancellationToken.None);
        command.CloseInput();
        command.CloseInput();

        Assert.Equal("one two", Text((await reading).Output));
        await Assert.ThrowsAnyAsync<IOException>(() =>
            command.WriteAsync("late"u8.ToArray(), CancellationToken.None).AsTask()
        );
    }

    /// <summary>Many packets. <see cref="Client.Channels.LongTransferTests"/> send more.</summary>
    [Fact]
    public async Task A_long_output_arrives_complete()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(
            $"bytes {ManagedHost.MostOutput}",
            CancellationToken.None
        );

        var (output, _) = await command.ReadToEndAsync();

        Assert.Equal(ManagedHost.MostOutput, output.Length);
        Assert.True(output.Index().All(at => at.Item == (byte)at.Index));
    }

    [Fact]
    public async Task A_canceled_read_loses_nothing()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync("cat", CancellationToken.None);
        using var cancel = new CancellationTokenSource();

        var waiting = command.ReadAsync(new byte[10], cancel.Token).AsTask();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await command.WriteAsync("after"u8.ToArray(), CancellationToken.None);
        command.CloseInput();

        Assert.Equal("after", Text((await command.ReadToEndAsync()).Output));
    }

    /// <summary>The host takes no input until told, so the write waits for its window.</summary>
    [Fact]
    public async Task A_canceled_write_stays_whole()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var command = await connection.StartCommandAsync(
            "hold",
            CancellationToken.None
        );
        var input = RandomNumberGenerator.GetBytes(3_000_000);
        using var cancel = new CancellationTokenSource();

        var waiting = command.WriteAsync(input, cancel.Token).AsTask();
        Assert.False(waiting.IsCompleted);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        var reading = command.ReadToEndAsync();
        host.Programs.Single().Release();
        await command.WriteAsync("end"u8.ToArray(), CancellationToken.None);
        command.CloseInput();

        var (output, _) = await reading;
        Assert.Equal(SHA256.HashData([.. input, .. "end"u8]), output);
    }

    [Fact]
    public async Task Disposing_ends_every_wait()
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var command = await connection.StartCommandAsync("hold", CancellationToken.None);
        var reading = command.ReadAsync(new byte[1], CancellationToken.None).AsTask();
        var writing = command.WriteAsync(new byte[3_000_000], CancellationToken.None).AsTask();
        var stopping = command.WaitForExitAsync(CancellationToken.None);

        await command.DisposeAsync().AsTask().Bounded();
        await command.DisposeAsync();

        foreach (var wait in new[] { reading, writing, stopping })
        {
            await Assert.ThrowsAnyAsync<IOException>(() => wait.Bounded());
        }
        await host.Programs.Single().Closed.Bounded();
    }

    [Fact]
    public async Task A_refused_program_leaves_the_connection_open()
    {
        await using var host = CreateHost(
            new HostBehavior { Password = "right", RefusePrograms = true }
        );
        await using var connection = await ConnectAsync(host);

        var shell = await Assert.ThrowsAsync<SshException>(() =>
            connection.OpenShellAsync("a", new TerminalSize(80, 24), CancellationToken.None)
        );
        var command = await Assert.ThrowsAsync<SshException>(() =>
            connection.StartCommandAsync("print text", CancellationToken.None)
        );

        Assert.Equal(
            (SshFailure.RequestRefused, SshFailure.RequestRefused),
            (shell.Failure, command.Failure)
        );
        Assert.False(connection.Closed.IsCancellationRequested);
    }

    private static string Text(byte[] data) => Encoding.UTF8.GetString(data);
}
