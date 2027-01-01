using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>Configuration files in memory, and a query for them.</summary>
internal sealed class MockConfig : IConfigFiles
{
    /// <summary>A full path on every system.</summary>
    internal static readonly string Home = Path.GetFullPath("/mock/home");

    internal static readonly string UserFile = Path.Combine(Home, ".ssh", "config");

    internal static readonly string SystemFile = Path.GetFullPath("/mock/etc/ssh_config");

    /// <summary>The text of each file.</summary>
    internal Dictionary<string, string> Texts { get; } = [];

    /// <summary>The paths that were read, in their order.</summary>
    internal List<string> Read { get; } = [];

    internal static MockConfig With(params string[] lines) =>
        new() { Texts = { [UserFile] = string.Join('\n', lines) } };

    internal static ConfigQuery Query(string host = "x") =>
        new(host, Home, "me")
        {
            UserFile = UserFile,
            MachineName = "desk.example",
            UserNumber = 1234,
        };

    /// <summary>Reads the lines as the user's file.</summary>
    internal static Task<HostConfig> For(string host, params string[] lines) =>
        With(lines).ReadAsync(Query(host));

    /// <summary>Reads the lines as the user's file, which has to fail.</summary>
    internal static async Task<ConfigException> FailAsync(params string[] lines) =>
        await Assert.ThrowsAsync<ConfigException>(() => For("x", lines));

    internal Task<HostConfig> ReadAsync(ConfigQuery query) =>
        HostConfig.ReadAsync(query, this, TestContext.Current.CancellationToken);

    public Task<string?> ReadAsync(string path, CancellationToken cancel)
    {
        Read.Add(path);
        return Task.FromResult(Texts.GetValueOrDefault(path));
    }

    /// <summary>Takes a <c>*</c> at the end only.</summary>
    public IReadOnlyList<string> Find(string pattern, CancellationToken cancel) =>
        pattern.EndsWith('*')
            ?
            [
                .. Texts
                    .Keys.Where(path => path.StartsWith(pattern[..^1], StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal),
            ]
            : [pattern];
}
