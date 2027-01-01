using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Waits with the shared bound.</summary>
internal static class Extensions
{
    /// <summary>
    /// Waits for flows that need each other. The first failure ends the wait, so it is the one that
    /// is reported, and not the time the others then wait in vain.
    /// </summary>
    internal static Task Together(params Task[] flows)
    {
        return AllAsync().Bounded();

        async Task AllAsync()
        {
            await foreach (var flow in Task.WhenEach(flows))
            {
                await flow;
            }
        }
    }

    /// <summary>
    /// The same with a name for each flow. The failure says which flow it was, and which ones had not
    /// ended: a flow that stalls shows only as the timeout of another.
    /// </summary>
    internal static async Task Together(string what, params (string Name, Task Flow)[] flows)
    {
        try
        {
            await Together([.. flows.Select(NameFailureAsync)]);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"{what}{Waiting()}", e);
        }

        string Waiting()
        {
            var waiting = flows.Where(flow => !flow.Flow.IsCompleted).Select(flow => flow.Name);
            var names = string.Join(", ", waiting);
            return names.Length == 0 ? "" : $"; no end of {names}";
        }

        async Task NameFailureAsync((string Name, Task Flow) flow)
        {
            try
            {
                await flow.Flow;
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(
                    $"{what}, {flow.Name}: {e.Message}{Waiting()}",
                    e
                );
            }
        }
    }

    /// <summary>
    /// Waits for a flow that needs another one. When the other fails first, its failure is reported and
    /// not the time this one then waits in vain.
    /// </summary>
    internal static async Task<T> Beside<T>(this Task<T> flow, Task other)
    {
        if (await Task.WhenAny(flow, other).Bounded() == other)
        {
            await other;
        }
        return await flow.Bounded();
    }

    /// <inheritdoc cref="Beside{T}"/>
    internal static async Task Beside(this Task flow, Task other)
    {
        if (await Task.WhenAny(flow, other).Bounded() == other)
        {
            await other;
        }
        await flow.Bounded();
    }

    /// <summary>Waits for a cancellation.</summary>
    internal static async Task WaitAsync(this CancellationToken token)
    {
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = token.Register(canceled.SetResult);
        await canceled.Task.Bounded();
    }

    /// <summary>Reads until the text appears and returns all of it.</summary>
    internal static async Task<string> ReadUntilAsync(this ITerminalChannel shell, string text)
    {
        using var bound = new CancellationTokenSource(TestSettings.Bound);
        var all = new StringBuilder();
        var buffer = new byte[4096];
        while (!all.ToString().Contains(text, StringComparison.Ordinal))
        {
            var count = await shell.ReadAsync(buffer, bound.Token);
            Assert.True(count > 0, $"The shell ended after: {all}");
            all.Append(Encoding.UTF8.GetString(buffer, 0, count));
        }
        return all.ToString();
    }

    internal static ValueTask WriteAsync(this ITerminalChannel shell, string text) =>
        shell.WriteAsync(Encoding.UTF8.GetBytes(text), CancellationToken.None);

    /// <summary>Reads a command's two outputs to the end.</summary>
    internal static async Task<(byte[] Output, byte[] Error)> ReadToEndAsync(
        this ISshCommand command
    )
    {
        using var bound = new CancellationTokenSource(TestSettings.Bound);
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var (count, isError) = await command.ReadAsync(buffer, bound.Token);
            if (count == 0)
            {
                return (output.ToArray(), error.ToArray());
            }
            (isError ? error : output).Write(buffer, 0, count);
        }
    }

    /// <summary>Runs a command to its end and returns what it printed.</summary>
    internal static async Task<string> RunAsync(this ISshConnection connection, string line)
    {
        await using var command = await connection.StartCommandAsync(line, CancellationToken.None);
        return Encoding.UTF8.GetString((await command.ReadToEndAsync()).Output);
    }
}
