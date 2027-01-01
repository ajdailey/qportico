using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.HostKeys;
using QPortico.Ssh.Tests.Fixture;
using LoginKeyFile = QPortico.Ssh.Client.Keys.KeyFile;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Key files that are no regular files, that others can read, and a login that ends at a bad moment.</summary>
public sealed class UnusualKeyFileTests : IAsyncLifetime
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();
    private readonly QPortico.Ssh.Client.Keys.KeyRing _ring = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly TestWorkers _workers;
    private readonly LoginTimer _timer;

    public UnusualKeyFileTests()
    {
        _workers = new TestWorkers(_log);
        _timer = new LoginTimer(TestSettings.Bound, new ManualTime(), _cancel.Token);
    }

    private string FilePath => _folder.File("mock.key");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
        _timer.Dispose();
        _cancel.Dispose();
        _ring.Dispose();
    }

    /// <summary>A plain open of a pipe waits for a writer, and neither a cancel nor the login's time ends it.</summary>
    [Theory]
    [InlineData("pipe")]
    [InlineData("link to a pipe")]
    [InlineData("socket")]
    [InlineData("/dev/zero")]
    [InlineData("/dev/null")]
    public async Task A_path_that_leads_to_no_regular_file_is_skipped(string kind)
    {
        SpecialFiles.SkipOnWindows();
        using var special = await MakeAsync(kind, FilePath);

        Assert.Null(await Open(new Questions()).OfferAsync().Bounded());

        Assert.EndsWith("not a file.", Assert.Single(_log.Warnings));
    }

    [Theory]
    [InlineData("pipe")]
    [InlineData("socket")]
    [InlineData("/dev/zero")]
    [InlineData("/dev/null")]
    public async Task A_public_key_that_is_no_regular_file_is_not_used(string kind)
    {
        SpecialFiles.SkipOnWindows();
        var (text, blob) = PemFiles.Create("nistP256", "pkcs8 aes");
        KeyFiles.Write(FilePath, text);
        using var special = await MakeAsync(kind, FilePath + ".pub");
        var asked = new Questions { Passphrases = [PemFiles.Passphrase] };

        var offered = await Open(asked).OfferAsync().Bounded();

        Assert.Equal(blob, offered!.Blob);
        Assert.Contains("not a file.", Assert.Single(_log.Lines));
    }

    [Theory]
    [InlineData(UnixFileMode.UserRead, false)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.GroupRead, true)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.OtherRead, true)]
    public async Task A_file_others_can_read_is_used_with_a_warning(UnixFileMode mode, bool warns)
    {
        SpecialFiles.SkipOnWindows();
        var (text, blob) = PemFiles.Create("nistP256", "pkcs8");
        File.WriteAllText(FilePath, text);
#pragma warning disable CA1416 // Skipped on Windows.
        File.SetUnixFileMode(FilePath, mode);
#pragma warning restore CA1416
        var asked = new Questions();

        var offered = await Open(asked).OfferAsync().Bounded();

        Assert.Equal(blob, offered!.Blob);
        Assert.Equal(warns ? [FilePath] : [], asked.Readable);
        Assert.Equal(
            warns ? [$"Other accounts can read the key file {FilePath}"] : [],
            _log.Warnings
        );
    }

    /// <summary>Nobody can change the rights there, so the user is not told each time.</summary>
    [Fact]
    public async Task A_file_system_without_rights_gives_only_a_line_in_the_log()
    {
        KeyFiles.Write(FilePath, PemFiles.Create("nistP256", "pkcs8").Text);
        var asked = new Questions();
        var os = new WatchedFiles { Readers = OtherReaders.Unknown };

        Assert.NotNull(await Open(asked, os).OfferAsync().Bounded());

        Assert.Empty(asked.Readable);
        Assert.Empty(_log.Warnings);
        Assert.Contains("stores no rights", Assert.Single(_log.Lines));
    }

    /// <summary>The user has answered, and no worker has the passphrase yet.</summary>
    [Fact]
    public async Task A_cancel_right_after_the_answer_leaves_no_passphrase()
    {
        KeyFiles.Write(FilePath, PemFiles.Create("nistP256", "pkcs8 aes").Text);
        var asked = new Questions
        {
            Passphrase = _ =>
            {
                _cancel.Cancel();
                return Questions.TypedAsync(PemFiles.Passphrase);
            },
        };
        using var watch = new SecretWatch();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Open(asked).OfferAsync().Bounded()
        );

        await _workers.Workers.CloseAsync(TestSettings.Bound);
        Assert.NotEmpty(watch.Made);
        Assert.False(watch.HoldsAnything);
    }

    private LoginKeyFile Open(Questions asked, OsTraits? os = null) =>
        new(FilePath, asked, _timer, _workers.Workers, _ring, _log, os ?? OsTraits.Current);

    private async Task<IDisposable?> MakeAsync(string kind, string path)
    {
        switch (kind)
        {
            case "pipe":
                await SpecialFiles.MakePipeAsync(path);
                return null;
            case "link to a pipe":
                await SpecialFiles.MakePipeAsync(_folder.File("target"));
                Links.ToFile(path, _folder.File("target"));
                return null;
            case "socket":
                return SpecialFiles.MakeSocket(path);
            default:
                Links.ToFile(path, kind);
                return null;
        }
    }
}
