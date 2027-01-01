using System.Security.Cryptography;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests;

public sealed class SkippedKeyTests
{
    /// <summary>A DSA key, an unknown encryption, a damaged file and one that is too large.</summary>
    [Fact]
    public async Task Each_unusable_file_is_named_in_a_warning_without_a_question()
    {
        using var folder = new TemporaryFolder();
        string[] texts =
        [
            PemEncoding.WriteString("DSA PRIVATE KEY", [48, 0]),
            "-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: MOCK,00\n\nAAAA\n",
            PemFiles.Create("nistP256", "pkcs8 aes").Text.Remove(100, 1),
            new(' ', KeyText.LargestFile + 1),
        ];
        var paths = texts.Select((_, index) => folder.File($"key{index}")).ToArray();
        foreach (var (path, text) in paths.Zip(texts))
        {
            KeyFiles.Write(path, text);
        }
        File.WriteAllText(folder.File("known_hosts"), "");
        var log = new TestLog();
        using var workers = new Workers(log);
        await using var host = new ManagedHost();
        var questions = new Questions { Passwords = ["right"] };

        await using var connection = await new SshConnector(log, workers).ConnectAsync(
            new SshTarget("127.0.0.1", "someone", host.Port)
            {
                Credentials =
                [
                    .. paths.Select(path => new SshKeyFileCredential(path)),
                    new SshPasswordCredential(),
                ],
                KnownHosts = [folder.File("known_hosts")],
                Timeout = TestSettings.Bound,
            },
            questions,
            CancellationToken.None
        );

        Assert.All(paths, path =>
            Assert.Single(log.Warnings, line => line.Contains(path, StringComparison.Ordinal))
        );
        Assert.Equal([$"trust {host.Fingerprint}", "password 1"], questions.Asked);
    }
}
