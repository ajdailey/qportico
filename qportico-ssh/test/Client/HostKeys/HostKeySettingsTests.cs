using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>The settings of a target that change how the host's key is checked. None makes the check weaker.</summary>
public sealed class HostKeySettingsTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();
    private readonly Questions _questions = new();

    private string First => _folder.File("known_hosts");

    private string Shared => _folder.File("shared");

    private string Revoked => _folder.File("revoked");

    private SshTarget Target =>
        new("river", "someone", 2222) { KnownHosts = [First], SharedKnownHosts = [Shared] };

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_key_in_a_shared_file_is_known()
    {
        Write(Shared, $"[river]:2222 {MockKeys.P256.Line}");

        await DecideAsync(Target);

        Assert.Empty(_questions.Asked);
    }

    [Theory]
    [InlineData("[river]:2222 {OTHER}", SshFailure.HostKeyChanged)]
    [InlineData("@revoked * {KEY}", SshFailure.HostKeyRevoked)]
    [InlineData("@revoked * damaged", SshFailure.KnownHostsUnreadable)]
    public async Task A_shared_file_can_refuse(string line, SshFailure failure)
    {
        Write(
            First,
            failure == SshFailure.HostKeyChanged ? "" : $"[river]:2222 {MockKeys.P256.Line}"
        );
        Write(Shared, line);

        Assert.Equal(failure, (await FailAsync(Target)).Failure);
    }

    [Fact]
    public async Task A_shared_file_is_never_written()
    {
        await DecideAsync(Target);
        Assert.Equal($"[river]:2222 {MockKeys.P256.Line}\n", File.ReadAllText(First));
        Assert.False(File.Exists(Shared));

        await DecideAsync(Target with { KnownHosts = [] });
        Assert.False(File.Exists(Shared));
        Assert.Equal([""], _questions.NotRemembered);
    }

    [Theory]
    [InlineData("shared", "@revoked * {KEY}", SshFailure.HostKeyRevoked)]
    [InlineData("shared", "[river]:2222 {OTHER}", SshFailure.HostKeyChanged)]
    [InlineData("revoked", "{KEY}", SshFailure.HostKeyRevoked)]
    public async Task What_changes_during_the_question_counts(
        string file,
        string line,
        SshFailure failure
    )
    {
        Write(Revoked, "");
        var questions = new Questions
        {
            Trust = (_, _) =>
            {
                Write(_folder.File(file), line);
                return ValueTask.FromResult(SshTrust.Always);
            },
        };

        var e = await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(Target with { RevokedKeys = Revoked }, questions)
        );

        Assert.Equal(failure, e.Failure);
        Assert.False(File.Exists(First));
    }

    /// <summary>It goes before every other file, and before the user's answer.</summary>
    [Fact]
    public async Task A_key_in_the_file_of_revoked_keys_is_refused()
    {
        Write(First, $"[river]:2222 {MockKeys.P256.Line}");
        Write(Revoked, MockKeys.P256.Line);

        var e = await FailAsync(Target with { RevokedKeys = Revoked });

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
        Assert.Equal(MockKeys.P256.Fingerprint, e.HostKey!.Fingerprint);
    }

    [Fact]
    public async Task Without_its_file_of_revoked_keys_no_known_key_counts()
    {
        Write(First, $"[river]:2222 {MockKeys.P256.Line}");
        var target = Target with { RevokedKeys = Revoked };

        Assert.Equal(SshFailure.RevokedKeysUnreadable, (await FailAsync(target)).Failure);
        var e = await Assert.ThrowsAsync<SshException>(() =>
            Decision(target, _questions).OfferAsync(CancellationToken.None).Bounded()
        );
        Assert.Equal(SshFailure.RevokedKeysUnreadable, e.Failure);
    }

    /// <summary>The key of the host, and that of the authority that vouches for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_certificate_does_not_help_a_revoked_key(bool ofAuthority)
    {
        using var key = TestKey.Ecdsa();
        using var authority = TestKey.Ecdsa();
        Write(First, $"@cert-authority * {PublicKey.Parse(authority.Blob).Line}");
        Write(Revoked, "");
        var target = Target with { RevokedKeys = Revoked };
        var identity = Identify(new MockCertificate(key, authority).Build());
        await DecideAsync(target, identity: identity);
        Assert.Empty(_questions.Asked);

        Write(Revoked, PublicKey.Parse((ofAuthority ? authority : key).Blob).Line);
        var e = await FailAsync(target, identity);

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
        Assert.Equal(ofAuthority, e.RevokedAuthority is not null);
    }

    /// <summary>As <c>ssh</c>: the name stands without a port and in lower case.</summary>
    [Fact]
    public async Task The_key_is_kept_under_the_name_for_it()
    {
        var target = Target with { KeyName = "Farm" };
        SshHostKey? shown = null;
        var questions = new Questions
        {
            Trust = (key, _) =>
            {
                shown = key;
                return ValueTask.FromResult(SshTrust.Always);
            },
        };

        await DecideAsync(target, questions);
        Assert.Equal($"farm {MockKeys.P256.Line}\n", File.ReadAllText(First));
        Assert.Equal(("river", 2222, "Farm"), (shown!.Host, shown.Port, shown.KeyName));

        await DecideAsync(target with { Host = "lake", Port = 22 });
        Assert.Empty(_questions.Asked);
        Assert.Contains(_log.Lines, line =>
            line.Contains("([river]:2222)", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("[river]:2222 {KEY}")]
    [InlineData("river {KEY}")]
    [InlineData("[farm]:2222 {KEY}")]
    public async Task Another_name_does_not_make_the_key_known(string line)
    {
        Write(First, line);

        await DecideAsync(Target with { KeyName = "farm" });

        Assert.Single(_questions.Asked);
    }

    /// <summary><c>ssh</c> looks only for the name that was given, and would accept the key.</summary>
    [Theory]
    [InlineData("farm")]
    [InlineData("river")]
    [InlineData("[river]:2222")]
    [InlineData("HASHED")]
    public async Task A_key_revoked_for_the_real_host_stays_revoked(string names)
    {
        names = names == "HASHED" ? new KnownHostsName("river", 2222).Write(hashed: true) : names;
        Write(First, $"farm {MockKeys.P256.Line}\n@revoked {names} {MockKeys.P256.Line}");

        var e = await FailAsync(Target with { KeyName = "farm" });

        Assert.Equal(SshFailure.HostKeyRevoked, e.Failure);
        Assert.Equal("farm", e.HostKey!.KeyName);
    }

    /// <summary>A certificate for the real host says nothing about the name that was asked for.</summary>
    [Theory]
    [InlineData("farm", true)]
    [InlineData("river", false)]
    public async Task A_certificate_must_have_the_name_for_the_key(string principal, bool trusted)
    {
        using var key = TestKey.Ecdsa();
        using var authority = TestKey.Ecdsa();
        Write(First, $"@cert-authority * {PublicKey.Parse(authority.Blob).Line}");
        var mock = new MockCertificate(key, authority)
        {
            Principals = [System.Text.Encoding.ASCII.GetBytes(principal)],
        };

        await DecideAsync(
            Target with
            {
                KeyName = "farm",
            },
            new Questions { TrustOther = _ => SshTrust.Once },
            Identify(mock.Build())
        );

        Assert.Equal(
            trusted,
            _log.Lines.Any(line => line.Contains("vouches", StringComparison.Ordinal))
        );
    }

    [Theory]
    [InlineData("far*")]
    [InlineData("farm,river")]
    [InlineData("farm river")]
    [InlineData("@revoked")]
    [InlineData("")]
    public async Task A_name_with_another_meaning_is_not_written(string name)
    {
        await DecideAsync(Target with { KeyName = name });

        Assert.False(File.Exists(First));
        Assert.Contains("not remembered", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[river]:2222 {OTHERTYPE}")]
    public async Task A_host_that_must_be_known_is_refused_without_a_question(string line)
    {
        Write(First, line);
        var before = File.ReadAllText(First);

        var e = await FailAsync(Target with { KnownHostsOnly = true });

        Assert.Equal(SshFailure.HostKeyUnknown, e.Failure);
        Assert.Equal(MockKeys.P256.Fingerprint, e.HostKey!.Fingerprint);
        Assert.Equal(before, File.ReadAllText(First));
    }

    [Fact]
    public async Task A_host_that_must_be_known_and_is_goes_on()
    {
        Write(First, $"[river]:2222 {MockKeys.P256.Line}");

        await DecideAsync(Target with { KnownHostsOnly = true });

        Assert.Empty(_questions.Asked);
    }

    [Fact]
    public async Task A_new_name_can_be_hidden()
    {
        await DecideAsync(Target with { HashNames = true });

        var text = File.ReadAllText(First);
        Assert.StartsWith("|1|", text, StringComparison.Ordinal);
        Assert.DoesNotContain("river", text, StringComparison.Ordinal);
        await DecideAsync(Target);
        Assert.Single(_questions.Asked);
    }

    private static HostIdentity Identify(byte[] certificate)
    {
        var read = Certificate.Parse(certificate);
        return new HostIdentity(read.Key!, read);
    }

    private async Task<SshException> FailAsync(SshTarget target, HostIdentity? identity = null)
    {
        var e = await Assert.ThrowsAsync<SshException>(() =>
            DecideAsync(target, identity: identity)
        );
        Assert.Empty(_questions.Asked);
        return e;
    }

    private Task DecideAsync(
        SshTarget target,
        Questions? questions = null,
        HostIdentity? identity = null
    ) =>
        Decision(target, questions ?? _questions)
            .DecideAsync(identity ?? new(MockKeys.P256), CancellationToken.None)
            .Bounded();

    private HostKeyDecision Decision(SshTarget target, Questions questions) =>
        new(target, questions, _log, OsTraits.Current, TimeProvider.System);

    private static void Write(string path, string text) =>
        File.WriteAllText(
            path,
            text.Replace("{OTHERTYPE}", MockKeys.P384.Line, StringComparison.Ordinal)
                .Replace("{OTHER}", MockKeys.OtherP256.Line, StringComparison.Ordinal)
                .Replace("{KEY}", MockKeys.P256.Line, StringComparison.Ordinal)
        );
}
