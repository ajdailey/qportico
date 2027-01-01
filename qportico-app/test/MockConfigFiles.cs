using System.Collections.Concurrent;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Tests;

/// <summary>Configuration files in memory. Nothing here reads the account's own.</summary>
internal sealed class MockConfigFiles(string home) : IConfigFiles
{
    /// <summary>The folder of the computer's file; a full path on every system, and it does not exist.</summary>
    internal static readonly string Computer = Path.GetFullPath("/mock/computer");

    internal static readonly string ComputerFile = Path.Combine(Computer, "ssh_config");

    private readonly ConcurrentDictionary<string, string> _texts = [];
    private readonly ConcurrentQueue<string> _read = [];
    private readonly TaskCompletionSource _begun = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    internal string UserFile { get; } = Path.Combine(home, ".ssh", "config");

    /// <summary>The paths that were read, in their order.</summary>
    internal IReadOnlyList<string> Read => [.. _read];

    /// <summary>Completes when the first reading has begun, before <see cref="Gate"/> holds it up.</summary>
    internal Task Begun => _begun.Task;

    /// <summary>Holds up each reading while not completed.</summary>
    internal Task Gate { get; set; } = Task.CompletedTask;

    internal void Set(string path, params string[] lines) =>
        _texts[path] = string.Join('\n', lines);

    internal void User(params string[] lines) => Set(UserFile, lines);

    public async Task<string?> ReadAsync(string path, CancellationToken cancel)
    {
        _read.Enqueue(path);
        _begun.TrySetResult();
        await Gate.WaitAsync(cancel);
        return _texts.GetValueOrDefault(path);
    }

    public IReadOnlyList<string> Find(string pattern, CancellationToken cancel) => [pattern];
}
