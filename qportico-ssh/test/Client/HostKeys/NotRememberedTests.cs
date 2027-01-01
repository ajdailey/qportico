using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The question promises to remember a key, so the user learns when that failed.</summary>
public sealed class NotRememberedTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly Questions _questions = new();

    private string FilePath => _folder.File("known_hosts");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_key_that_was_written_is_not_mentioned()
    {
        await DecideAsync([FilePath]);

        Assert.True(File.Exists(FilePath));
        Assert.Empty(_questions.NotRemembered);
    }

    [Fact]
    public async Task Without_a_file_none_is_named()
    {
        await DecideAsync([]);

        Assert.Equal([""], _questions.NotRemembered);
    }

    [Theory]
    [InlineData("a name with another meaning")]
    [InlineData("a refusal of the system")]
    [InlineData("a failure of the system")]
    [InlineData("a line that never arrives whole")]
    public async Task Every_reason_names_the_first_file(string reason)
    {
        var os = reason switch
        {
            "a refusal of the system" => new WatchedFiles
            {
                Appending = () => throw new UnauthorizedAccessException("mock"),
            },
            "a failure of the system" => new WatchedFiles
            {
                Appending = () => throw new IOException("mock"),
            },
            "a line that never arrives whole" => new WatchedFiles { BrokenWrites = 2 },
            _ => new WatchedFiles(),
        };

        await DecideAsync(
            [FilePath, _folder.File("second")],
            os,
            reason == "a name with another meaning" ? "ti,tan" : "river"
        );

        Assert.Equal([FilePath], _questions.NotRemembered);
    }

    [Fact]
    public async Task The_null_device_is_named_too()
    {
        await DecideAsync([SpecialFiles.NullDevice]);

        Assert.Equal([SpecialFiles.NullDevice], _questions.NotRemembered);
    }

    /// <summary>A key that another login has written meanwhile is remembered.</summary>
    [Fact]
    public async Task A_key_that_is_known_by_now_is_not_mentioned()
    {
        var os = new WatchedFiles
        {
            Appending = () => File.WriteAllText(FilePath, $"river {MockKeys.P256.Line}\n"),
        };

        await DecideAsync([FilePath], os);

        Assert.Empty(_questions.NotRemembered);
    }

    private Task DecideAsync(string[] files, OsTraits? os = null, string host = "river") =>
        new HostKeyDecision(
            new SshTarget(host, "someone") { KnownHosts = files },
            _questions,
            new TestLog(),
            os ?? OsTraits.Current,
            TimeProvider.System
        )
            .DecideAsync(new(MockKeys.P256), CancellationToken.None)
            .Bounded();
}
