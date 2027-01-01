using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using QPortico.Core.Security;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>A user who answers as the test says, and notes what was asked.</summary>
internal sealed class Questions : ISshQuestions
{
    internal ConcurrentQueue<string> Asked { get; } = [];

    /// <summary>The secrets it gave, which the module has to dispose.</summary>
    internal ConcurrentQueue<SecretText> Given { get; } = [];

    /// <summary>The characters of those secrets; zero once they were disposed.</summary>
    internal ConcurrentQueue<char[]> Texts { get; } = [];

    /// <summary>The banners it was shown.</summary>
    internal ConcurrentQueue<string> Banners { get; } = [];

    internal Func<SshHostKey, CancellationToken, ValueTask<SshTrust>> Trust { get; init; } =
        (_, _) => ValueTask.FromResult(SshTrust.Always);

    /// <summary>The answer to the strong warning, and what it was about.</summary>
    internal Func<SshHostKeyWarning, SshTrust> TrustOther { get; init; } = _ => SshTrust.No;

    /// <summary>The passwords for the first, second and further attempts; null after the last.</summary>
    internal string?[] Passwords { get; init; } = [];

    /// <summary>Answers in place of <see cref="Passwords"/> when it is set.</summary>
    internal Func<CancellationToken, Task<SecretText?>>? Password { get; init; }

    /// <summary>The new passwords for the first, second and further attempts.</summary>
    internal string?[] NewPasswords { get; init; } = [];

    internal string?[] Passphrases { get; init; } = [];

    /// <summary>Answers in place of <see cref="Passphrases"/> when it is set.</summary>
    internal Func<CancellationToken, Task<SecretText?>>? Passphrase { get; init; }

    internal Func<SshInteractiveRequest, IReadOnlyList<string>?> Answer { get; init; } = _ => null;

    /// <summary>The user at the questions of jump hosts, by the host's port; the same user when it has none.</summary>
    internal Dictionary<int, Questions> Jumps { get; init; } = [];

    public ISshQuestions ForJump(SshTarget host)
    {
        Asked.Enqueue($"jump {host}");
        return Jumps.GetValueOrDefault(host.Port, this);
    }

    public ValueTask<SshTrust> TrustHostAsync(
        SshHostKey key,
        bool hasAuthority,
        CancellationToken cancel
    )
    {
        Asked.Enqueue($"trust {(hasAuthority ? "despite an authority " : "")}{key.Fingerprint}");
        return Trust(key, cancel);
    }

    public ValueTask<SshTrust> TrustOtherKeyAsync(
        SshHostKeyWarning warning,
        CancellationToken cancel
    )
    {
        Asked.Enqueue($"trust other {warning.Shown.Fingerprint}");
        return ValueTask.FromResult(TrustOther(warning));
    }

    /// <summary>The programs it was asked about.</summary>
    internal ConcurrentQueue<SshProgram> Programs { get; } = [];

    /// <summary>The answer to each; yes by default.</summary>
    internal Func<CancellationToken, Task<bool>> AllowProgram { get; init; } =
        _ => Task.FromResult(true);

    public async ValueTask<bool> AllowProgramAsync(SshProgram program, CancellationToken cancel)
    {
        Asked.Enqueue($"program {program}");
        Programs.Enqueue(program);
        return await AllowProgram(cancel);
    }

    /// <summary>The passwords for a proxy.</summary>
    internal string?[] ProxyPasswords { get; init; } = [];

    /// <summary>Answers in place of <see cref="ProxyPasswords"/> when it is set.</summary>
    internal Func<CancellationToken, Task<SecretText?>>? ProxyPassword { get; init; }

    public ValueTask<SecretText?> ProxyPasswordAsync(
        SshProxy proxy,
        SshProxyLogin login,
        int attempt,
        CancellationToken cancel
    )
    {
        Asked.Enqueue(
            $"proxy {(login == SshProxyLogin.Password ? "password" : login)} {attempt} {proxy}"
        );
        return ProxyPassword is null
            ? GiveAsync(ProxyPasswords.ElementAtOrDefault(attempt - 1))
            : new ValueTask<SecretText?>(ProxyPassword(cancel));
    }

    public ValueTask<SecretText?> PasswordAsync(int attempt, CancellationToken cancel)
    {
        Asked.Enqueue($"password {attempt}");
        return Password is null
            ? GiveAsync(Passwords.ElementAtOrDefault(attempt - 1))
            : new ValueTask<SecretText?>(Password(cancel));
    }

    public ValueTask<SecretText?> NewPasswordAsync(
        string prompt,
        int attempt,
        CancellationToken cancel
    )
    {
        Asked.Enqueue($"new password {attempt} {prompt}");
        return GiveAsync(NewPasswords.ElementAtOrDefault(attempt - 1));
    }

    public ValueTask<SecretText?> PassphraseAsync(
        string path,
        IReadOnlyList<SshTarget> alsoFor,
        int attempt,
        CancellationToken cancel
    )
    {
        Asked.Enqueue(
            string.Join(" and for ", [$"passphrase {attempt} {Path.GetFileName(path)}", .. alsoFor])
        );
        return Passphrase is null
            ? GiveAsync(Passphrases.ElementAtOrDefault(attempt - 1))
            : new ValueTask<SecretText?>(Passphrase(cancel));
    }

    public ValueTask<IReadOnlyList<SecretText>?> AnswerAsync(
        SshInteractiveRequest request,
        CancellationToken cancel
    )
    {
        Asked.Enqueue($"answer {request.Title}");
        return ValueTask.FromResult<IReadOnlyList<SecretText>?>(
            Answer(request)?.Select(Give).ToArray()
        );
    }

    private ValueTask<SecretText?> GiveAsync(string? text) =>
#pragma warning disable CA2000 // The module under test disposes it; the tests check that.
        ValueTask.FromResult(text is null ? null : Give(text));
#pragma warning restore CA2000

    /// <summary>What the user has typed.</summary>
    internal static Task<SecretText?> TypedAsync(string text) =>
        Task.FromResult<SecretText?>(new SecretText(text));

    /// <summary>Makes a secret and notes it.</summary>
    internal SecretText Give(string text)
    {
        var secret = new SecretText(text);
        Texts.Enqueue(TextOf(secret));
        Given.Enqueue(secret);
        return secret;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_text")]
    private static extern ref char[] TextOf(SecretText secret);

    /// <summary>The signatures of the agent it was asked about.</summary>
    internal ConcurrentQueue<SshAgentUse> AgentUses { get; } = [];

    /// <summary>The answer to each; no by default.</summary>
    internal Func<SshAgentUse, CancellationToken, Task<bool>> Allow { get; set; } =
        (_, _) => Task.FromResult(false);

    public async ValueTask<bool> AllowAgentUseAsync(SshAgentUse use, CancellationToken cancel)
    {
        AgentUses.Enqueue(use);
        return await Allow(use, cancel);
    }

    /// <summary>The pauses it was told about.</summary>
    internal ConcurrentQueue<SshAgentPause> Pauses { get; } = [];

    public void WarnAgentPaused(SshAgentPause pause) => Pauses.Enqueue(pause);

    public void ShowBanner(string text) => Banners.Enqueue(text);

    /// <summary>The key files it was warned about.</summary>
    internal ConcurrentQueue<string> Readable { get; } = [];

    public void WarnReadableKeyFile(string path) => Readable.Enqueue(path);

    /// <summary>The known-hosts files a trusted key could not be written to; "" for none at all.</summary>
    internal ConcurrentQueue<string> NotRemembered { get; } = [];

    public void WarnHostNotRemembered(string? path) => NotRemembered.Enqueue(path ?? "");

    /// <summary>The certificates that replaced a known key.</summary>
    internal ConcurrentQueue<SshHostCertificate> Replaced { get; } = [];

    public void WarnHostKeyReplaced(SshHostCertificate certificate) =>
        Replaced.Enqueue(certificate);

    /// <summary>The weaker protection of a jump host.</summary>
    internal ConcurrentQueue<SshProtection> Protections { get; } = [];

    public void WarnJumpProtection(SshProtection protection) => Protections.Enqueue(protection);

    /// <summary>The lines without effect that can be meant to revoke a key.</summary>
    internal ConcurrentQueue<(string File, int Line, bool HasUnknownMarker)> Ignored { get; } = [];

    public void WarnRevocationIgnored(string path, int line, bool hasUnknownMarker) =>
        Ignored.Enqueue((path, line, hasUnknownMarker));
}
