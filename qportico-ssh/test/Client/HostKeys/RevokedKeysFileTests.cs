using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The user's file of revoked keys: each line is a key, or nobody can log in.</summary>
public sealed class RevokedKeysFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    private string FilePath => _folder.File("revoked");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Each_line_is_a_key_for_every_host()
    {
        File.WriteAllText(
            FilePath,
            $"\uFEFF# comment\r\n\r\n \t{MockKeys.P256.Line} a comment\r\n\t# more\n{MockKeys.P384.Line}"
        );

        var lines = (await ReadAsync()).Lines;

        Assert.Equal([3, 5], lines.Select(line => line.Number));
        Assert.All(lines, line =>
            Assert.Equal((LineKind.Revoked, true), (line.Kind, line.EveryHost))
        );
        Assert.True(lines[0].Key!.Is(MockKeys.P256));
        Assert.True(lines[1].Key!.Is(MockKeys.P384));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("# only a comment")]
    public async Task A_file_without_a_key_revokes_nothing(string text)
    {
        File.WriteAllText(FilePath, text);

        Assert.Empty((await ReadAsync()).Lines);
    }

    [Fact]
    public async Task The_null_device_revokes_nothing()
    {
        var path = OperatingSystem.IsWindows() ? @"\\.\NUL" : "/dev/null";

        Assert.Empty(
            (
                await new RevokedKeysFile(path, OsTraits.Current).ReadAsync(CancellationToken.None)
            ).Lines
        );
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("ssh-ed25519")]
    [InlineData("ssh-ed25519 AAAA")]
    [InlineData("ssh-mock TYPE")]
    [InlineData("river KEY")]
    [InlineData("@revoked * KEY")]
    [InlineData("no-pty KEY")]
    [InlineData("SHA256:mock")]
    [InlineData("CERTIFICATE")]
    public async Task Another_line_ends_the_attempt(string line)
    {
        using var key = TestKey.Ecdsa();
        File.WriteAllText(
            FilePath,
            "# comment\n"
                + line.Replace("KEY", MockKeys.P256.Line, StringComparison.Ordinal)
                    .Replace(
                        "ssh-mock TYPE",
                        MockKeys.Any("ssh-mock", [1]),
                        StringComparison.Ordinal
                    )
                    .Replace(
                        "CERTIFICATE",
                        new MockCertificate(key, key).Line(),
                        StringComparison.Ordinal
                    )
        );

        var e = await FailAsync();

        Assert.Contains("in line 2.", e.Message, StringComparison.Ordinal);
    }

    /// <summary>The start of a list as <c>ssh-keygen -k</c> writes it.</summary>
    [Fact]
    public async Task A_binary_list_is_named_as_such()
    {
        File.WriteAllBytes(FilePath, "SSHKRL\n\0\0\0\0\x01"u8.ToArray());

        Assert.Contains("binary", (await FailAsync()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_file_ends_the_attempt() => await FailAsync();

    [Fact]
    public async Task A_folder_ends_the_attempt()
    {
        Directory.CreateDirectory(FilePath);

        await FailAsync();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_number_of_keys_has_a_bound(int more, bool allowed)
    {
        // The file stays below the bound of its length.
        var line = MockKeys.P256.Line + "\n";
        var text = new StringBuilder();
        for (var i = 0; i < RevokedKeysFile.MostKeys + more; i++)
        {
            text.Append(line);
        }
        File.WriteAllText(FilePath, text.ToString());

        if (allowed)
        {
            Assert.Equal(RevokedKeysFile.MostKeys, (await ReadAsync()).Lines.Count);
            return;
        }
        Assert.Contains("more than", (await FailAsync()).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_length_has_a_bound(int more, bool allowed)
    {
        await File.WriteAllTextAsync(
            FilePath,
            "#" + new string('x', KnownHostsFile.Longest - 1 + more),
            CancellationToken.None
        );

        if (allowed)
        {
            Assert.Empty((await ReadAsync()).Lines);
            return;
        }
        await FailAsync();
    }

    private Task<KnownHostsContent> ReadAsync() =>
        new RevokedKeysFile(FilePath, OsTraits.Current).ReadAsync(CancellationToken.None).Bounded();

    private async Task<SshException> FailAsync()
    {
        var e = await Assert.ThrowsAsync<SshException>(ReadAsync);
        Assert.Equal((SshFailure.RevokedKeysUnreadable, FilePath), (e.Failure, e.FilePath));
        return e;
    }
}
