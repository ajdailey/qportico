using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Contract;

public abstract class HostKeyContract(Subject subject) : SshContract(subject)
{
    private static readonly SshPasswordCredential _password = new();

    [Fact]
    public async Task An_unknown_key_is_asked_about_once_and_remembered()
    {
        await using var host = CreateHost();
        var target = Target(host, _password);
        // No line end: the new line must not join this one.
        File.WriteAllText(KnownHosts, "# a comment");
        var questions = new Questions { Passwords = ["right"] };

        for (var i = 0; i < 2; i++)
        {
            await using var connection = await Connector.ConnectAsync(
                target,
                questions,
                CancellationToken.None
            );
            Assert.Equal(
                new SshHostKey(target.Host, host.Port, "ecdsa-sha2-nistp256", host.Fingerprint),
                connection.Protection.HostKey
            );
        }

        Assert.Equal([$"trust {host.Fingerprint}", "password 1", "password 1"], questions.Asked);
        Assert.Equal(["# a comment", host.KnownHostsLine], File.ReadAllLines(KnownHosts));
    }

    [Fact]
    public async Task A_key_goes_to_the_first_file_even_when_its_folder_is_missing()
    {
        await using var host = CreateHost();
        var first = Folder.File("new", "known_hosts");
        var second = Folder.File("second");
        var target = Target(host, _password) with { KnownHosts = [first, second] };

        await using var connection = await Connector.ConnectAsync(
            target,
            new Questions { Passwords = ["right"] },
            CancellationToken.None
        );

        Assert.Equal([host.KnownHostsLine], File.ReadAllLines(first));
        Assert.False(File.Exists(second));
    }

    [Fact]
    public async Task The_null_device_remembers_no_host()
    {
        SpecialFiles.SkipOnWindows();
        await using var host = CreateHost();
        var link = Folder.File("null");
        Links.ToFile(link, SpecialFiles.NullDevice);
        var target = Target(host, _password) with { KnownHosts = [link] };
        var questions = new Questions { Passwords = ["right"] };

        for (var i = 0; i < 2; i++)
        {
            await using var connection = await Connector.ConnectAsync(
                target,
                questions,
                CancellationToken.None
            );
        }

        var asked = $"trust {host.Fingerprint}";
        Assert.Equal([asked, "password 1", asked, "password 1"], questions.Asked);
    }

    /// <summary>On every system by its bare name, which is in no folder on Windows.</summary>
    [Fact]
    public async Task The_null_device_as_known_hosts_file_does_not_stop_the_login()
    {
        await using var host = CreateHost();
        var target = Target(host, _password) with { KnownHosts = [SpecialFiles.NullDevice] };
        var questions = new Questions { Passwords = ["right"] };

        await using var connection = await Connector.ConnectAsync(
            target,
            questions,
            CancellationToken.None
        );

        Assert.Equal([$"trust {host.Fingerprint}", "password 1"], questions.Asked);
        Assert.Equal([SpecialFiles.NullDevice], questions.NotRemembered);
    }

    [Fact]
    public async Task A_key_that_cannot_be_remembered_is_reported_and_does_not_stop_the_login()
    {
        await using var host = CreateHost();
        var questions = new Questions { Passwords = ["right"] };
        File.WriteAllText(Folder.File("file"), "");
        var target = Target(host, _password) with
        {
            KnownHosts = [Folder.File("file", "known_hosts")],
        };

        await using var connection = await Connector.ConnectAsync(
            target,
            questions,
            CancellationToken.None
        );

        Assert.Equal(target.KnownHosts, questions.NotRemembered);
        Assert.Equal("text", await connection.RunAsync("print text"));
    }

    [Fact]
    public async Task A_key_trusted_once_is_not_written_and_asked_about_again()
    {
        await using var host = CreateHost();
        var target = Target(host, _password);
        File.Delete(KnownHosts);
        var questions = new Questions
        {
            Passwords = ["right"],
            Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
        };

        for (var i = 0; i < 2; i++)
        {
            await using var connection = await Connector.ConnectAsync(
                target,
                questions,
                CancellationToken.None
            );
            Assert.False(File.Exists(KnownHosts));
        }

        var trust = $"trust {host.Fingerprint}";
        Assert.Equal([trust, "password 1", trust, "password 1"], questions.Asked);
    }

    [Fact]
    public async Task A_key_the_user_does_not_trust_ends_the_attempt()
    {
        await using var host = CreateHost();
        var target = Target(host, _password);
        File.Delete(KnownHosts);
        var questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.No) };

        var e = await FailAsync(target, questions, SshFailure.HostNotTrusted);

        Assert.Equal(host.Fingerprint, e.HostKey?.Fingerprint);
        Assert.False(File.Exists(KnownHosts));
        Assert.Empty(host.Passwords);
    }

    [Theory]
    [InlineData("", SshFailure.HostKeyChanged)]
    [InlineData("@revoked ", SshFailure.HostKeyRevoked)]
    public async Task A_changed_or_revoked_key_ends_the_attempt_without_a_question(
        string marker,
        SshFailure failure
    )
    {
        await using var host = CreateHost();
        await using var other = CreateHost();
        var target = Target(host, _password);
        var known =
            marker.Length > 0
                ? marker + host.KnownHostsLine
                : other.KnownHostsLine.Replace($":{other.Port} ", $":{host.Port} ");
        File.WriteAllText(KnownHosts, known + "\n");
        var questions = new Questions { Passwords = ["right"] };

        var e = await FailAsync(target, questions, failure);

        Assert.Equal(
            new SshHostKey(target.Host, host.Port, "ecdsa-sha2-nistp256", host.Fingerprint),
            e.HostKey
        );
        Assert.Empty(questions.Asked);
        Assert.Empty(host.Passwords);
        Assert.Equal([known], File.ReadAllLines(KnownHosts));
    }

    /// <summary>The file could say that the key is revoked or another one.</summary>
    [Fact]
    public async Task A_known_hosts_file_that_cannot_be_read_ends_the_attempt()
    {
        await using var host = CreateHost();
        var target = Target(host, _password);
        var questions = new Questions { Passwords = ["right"] };
        await using var held = new FileStream(
            KnownHosts,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None
        );

        var e = await FailAsync(target, questions, SshFailure.KnownHostsUnreadable);

        Assert.Equal(KnownHosts, e.FilePath);
        Assert.Null(e.HostKey);
        Assert.Empty(questions.Asked);
    }
}
