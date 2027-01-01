using System.Diagnostics;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// An SSH agent of the test's own, with its socket in the test's folder. While it runs, the variable of this
/// process names it, so the test must run alone.
/// </summary>
internal sealed class TestAgent : IAsyncDisposable
{
    private readonly Process _process;
    private readonly string _address;
    private readonly string? _before = Environment.GetEnvironmentVariable(NoAgent.Variable);

    private TestAgent(Process process, string address)
    {
        _process = process;
        _address = address;
        Environment.SetEnvironmentVariable(NoAgent.Variable, address);
    }

    /// <summary>Starts an agent, and waits until it listens.</summary>
    /// <param name="address">The path of its socket.</param>
    internal static async Task<TestAgent> StartAsync(string address)
    {
        var agent = new TestAgent(
            Process.Start(
                new ProcessStartInfo("ssh-agent", ["-D", "-a", address])
                {
                    RedirectStandardOutput = true,
                }
            )!,
            address
        );
        try
        {
            // It prints the address once it listens there.
            Assert.NotNull(
                await agent
                    ._process.StandardOutput.ReadLineAsync(CancellationToken.None)
                    .AsTask()
                    .Bounded()
            );
            return agent;
        }
        catch
        {
            await agent.DisposeAsync();
            throw;
        }
    }

    /// <summary>Runs a program that talks to this agent.</summary>
    internal Task<string> RunAsync(string name, params string[] arguments) =>
        Tool.RunAsync(name, arguments, (NoAgent.Variable, _address));

    public async ValueTask DisposeAsync()
    {
        Environment.SetEnvironmentVariable(NoAgent.Variable, _before);
        using (_process)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync(CancellationToken.None).Bounded();
        }
    }
}
