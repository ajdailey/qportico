using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Connection;

/// <summary>A builder over files in memory and an empty home folder.</summary>
internal sealed class BuilderFixture : IDisposable
{
    private readonly TemporaryFolder _home = new();

    internal BuilderFixture()
    {
        Directory.CreateDirectory(_home.File(".ssh"));
        Files = new MockConfigFiles(_home.Path);
    }

    internal MockConfigFiles Files { get; }

    internal TextLog Log { get; } = new();

    internal string Computer { get; set; } = MockConfigFiles.Computer;

    internal Dictionary<string, string> Environment { get; } = [];

    /// <summary>A path in the user's SSH folder.</summary>
    internal string Ssh(string name) => _home.File(".ssh", name);

    internal Task<HostPlan> Plan(string destination, params string[] lines) =>
        Plan(Destination.Parse(destination)!, lines);

    internal async Task<HostPlan> Plan(HostRequest request, params string[] lines)
    {
        if (lines.Length > 0)
        {
            Files.User(lines);
        }
        var services = new SessionServices(null!, null!, _home.Path, "local", Environment)
        {
            ComputerFolder = Computer,
            ConfigFiles = _ => Files,
        };
        return await new TargetBuilder(services, new LinuxTraits(), Log, new()).BuildAsync(
            request,
            TestContext.Current.CancellationToken
        );
    }

    internal async Task<SshTarget> Target(string destination, params string[] lines) =>
        (await Plan(destination, lines)).Target;

    /// <summary>The hosts of the route, the destination first.</summary>
    internal static IEnumerable<SshTarget> Route(SshTarget? target)
    {
        for (; target is not null; target = (target.Route as SshJump)?.Host)
        {
            yield return target;
        }
    }

    public void Dispose() => _home.Dispose();
}

/// <summary>Keeps the lines of a log.</summary>
internal sealed class TextLog : ILogger
{
    private readonly List<string> _lines = [];

    /// <summary>Everything, with the text of each exception.</summary>
    internal string Text => string.Join('\n', _lines);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    ) => _lines.Add($"{formatter(state, exception)}{exception}");
}
