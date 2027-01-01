using System.Text;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Client.HostKeys;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// Compares the names of known-hosts lines with <c>ssh-keygen</c>, always with <c>-f</c>, so that it
/// never opens a file of the account.
/// </summary>
public sealed class KnownHostsNameTests : IDisposable
{
    private readonly TemporaryFolder _folder;

    public KnownHostsNameTests()
    {
        Assert.SkipWhen(
            Tool.Find(OperatingSystem.IsWindows() ? "ssh-keygen.exe" : "ssh-keygen") is null,
            "ssh-keygen is not installed."
        );
        // After the skip, which throws: nothing is disposed then.
        _folder = new TemporaryFolder();
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("river", 22)]
    [InlineData("RiVer.Example", 22)]
    [InlineData("river", 2222)]
    [InlineData("127.0.0.1", 2222)]
    [InlineData("fe80::1", 22)]
    public async Task Names_it_hashes_match(string host, int port)
    {
        var path = _folder.File("known_hosts");
        var name = new KnownHostsName(host, port);
        await WriteAsync(path, name.Write(hashed: false));

        await Tool.RunAsync("ssh-keygen", ["-H", "-f", path]);

        var line = (await File.ReadAllTextAsync(path, CancellationToken.None)).TrimEnd();
        Assert.StartsWith("|1|", line, StringComparison.Ordinal);
        Assert.NotNull(Read(line, name));
        Assert.Null(Read(line, new KnownHostsName(host, port + 1)));
        Assert.Null(Read(line, new KnownHostsName(host + "x", port)));
    }

    [Theory]
    [InlineData("river", 22, false)]
    [InlineData("river", 22, true)]
    [InlineData("RiVer", 2222, false)]
    [InlineData("RiVer", 2222, true)]
    [InlineData("fe80::1", 2222, true)]
    public async Task It_finds_the_names_we_write(string host, int port, bool hashed)
    {
        var path = _folder.File("known_hosts");
        await WriteAsync(path, new KnownHostsName(host, port).Write(hashed));

        Assert.True(await FindsAsync(path, host, port));
        Assert.False(await FindsAsync(path, host + "x", port));
        Assert.False(await FindsAsync(path, host, port + 1));
    }

    [Theory]
    [InlineData("river")]
    [InlineData("RIVER")]
    [InlineData("a,river")]
    [InlineData("r?ver")]
    [InlineData("ri*,!*x")]
    [InlineData("*,!river")]
    [InlineData("!river,*")]
    [InlineData("!other")]
    [InlineData("*")]
    [InlineData("**ver")]
    [InlineData("[river]:2222")]
    [InlineData("[river]:22")]
    [InlineData("[r*]:2222")]
    [InlineData("[river]:*")]
    public async Task Patterns_match_alike(string names)
    {
        var path = _folder.File("known_hosts");
        await WriteAsync(path, names);
        var line = await File.ReadAllTextAsync(path, CancellationToken.None);

        foreach (var (host, port) in new[] { ("river", 22), ("river", 2222), ("other", 22) })
        {
            Assert.Equal(
                await FindsAsync(path, host, port),
                Read(line.TrimEnd(), new KnownHostsName(host, port)) is not null
            );
        }
    }

    private static Task WriteAsync(string path, string names) =>
        File.WriteAllTextAsync(path, $"{names} {MockKeys.P256.Line}\n", CancellationToken.None);

    /// <summary>
    /// It takes the name as the file has it, and leaves the lower case, in which <c>ssh</c> hashes, to
    /// its caller.
    /// </summary>
    private static async Task<bool> FindsAsync(string path, string host, int port)
    {
        host = host.ToLowerInvariant();
        var name = port == 22 ? host : $"[{host}]:{port}";
        var (code, output, errors) = await Tool.TryAsync("ssh-keygen", ["-F", name, "-f", path]);
        Assert.Equal("", errors);
        Assert.Equal(code == 0, output.Contains(MockKeys.P256.Line, StringComparison.Ordinal));
        return code == 0;
    }

    private static KnownHostsLine? Read(string line, KnownHostsName name) =>
        KnownLine.Read(Encoding.UTF8.GetBytes(line), name);
}
