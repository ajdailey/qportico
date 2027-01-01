using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Concurrency;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// One key file in one login: what to offer to the host, and when to ask the user. The host is asked
/// first wherever the public key is known without the passphrase.
/// </summary>
/// <remarks>
/// Call <see cref="OfferAsync"/> until it returns null. After each key it returns, call
/// <see cref="UnlockAsync"/> when the host accepts it, or <see cref="Refused"/>. A file that cannot be
/// used is skipped with a line in the log, never with an exception.
/// </remarks>
/// <param name="path">The file.</param>
/// <param name="questions">Asks for the passphrase.</param>
/// <param name="timer">Stands still while the user answers and while the key is unlocked.</param>
/// <param name="workers">Unlock the key.</param>
/// <param name="ring">Owns the keys.</param>
/// <param name="log">Learns why a file is skipped.</param>
/// <param name="os">Opens the files.</param>
internal sealed class KeyFile(
    string path,
    ISshQuestions questions,
    LoginTimer timer,
    Workers workers,
    KeyRing ring,
    IClientLog log,
    OsTraits os
)
{
    /// <summary>The most times the user is asked for the passphrase.</summary>
    internal const int MostAttempts = 3;

    private readonly string _shown = ShownText.Of(path);

    /// <summary>Has the key when another host on the way has needed its passphrase; null without such hosts.</summary>
    internal SharedKeys? Shared { private get; init; }

    private bool _read;

    /// <summary>Whether the log has the certificate.</summary>
    private bool _named;

    /// <summary>What to ask the passphrase for; null once it was asked or is not needed.</summary>
    private LockedKey? _locked;

    /// <summary>The private key, once it is known.</summary>
    private PrivateKey? _key;

    /// <summary>The key the host is asked about.</summary>
    private PublicKey? _offered;

    /// <summary>The certificate beside the file. Its key can still be another one.</summary>
    private Certificate? _certificate;

    /// <summary>The file beside this one whose key is offered before the passphrase is known.</summary>
    private string _beside = PublicKeyFile.PathFor(path);

    /// <summary>Returns the next key to ask the host about, or null when the file has none left.</summary>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal async Task<PublicKey?> OfferAsync()
    {
        _offered = null;
        if (!_read)
        {
            _read = true;
            _offered = await SkipOnFailureAsync(ReadAsync).ConfigureAwait(false);
        }
        else
        {
            // Another key than the one beside the file was in it.
            _offered = _key?.PublicKey;
        }
        return _offered;
    }

    /// <summary>Returns the certificate for an offered key, or null when there is none for it.</summary>
    internal Certificate? CertificateFor(PublicKey key)
    {
        if (_certificate is null)
        {
            return null;
        }
        var shown = ShownText.Of(CertificateFile.PathFor(path));
        if (!_certificate.KeyBlob.Span.SequenceEqual(key.Blob.Span))
        {
            log.Warning($"Not used: {shown}. It is for another key than the one in {_shown}");
            return null;
        }
        if (!_named)
        {
            // Once a login: a file that starts anew has the certificate again, and the host can have refused it.
            _named = true;
            log.Information($"Offers the certificate of {shown}: {_certificate}");
        }
        return _certificate;
    }

    /// <summary>Returns the private key for the offered one. The ring owns it, or <see cref="Shared"/>.</summary>
    /// <returns>
    /// Null when there is none: the user gave no passphrase, or the file holds another key, which the next
    /// <see cref="OfferAsync"/> then returns.
    /// </returns>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal async Task<PrivateKey?> UnlockAsync()
    {
        var offered = _offered ?? throw new InvalidOperationException("No key was offered.");
        _offered = null;
        if (_key is null && _locked is not null)
        {
            _key = await SkipOnFailureAsync(AskAsync).ConfigureAwait(false);
        }
        if (_key is null || _key.PublicKey.Blob.Span.SequenceEqual(offered.Blob.Span))
        {
            var key = _key;
            _key = null;
            return key;
        }
        log.Warning($"The key in {_shown} is not the one in {ShownText.Of(_beside)}. " + Repair());
        return null;
    }

    /// <summary>The host does not take the offered key. A private one is cleared.</summary>
    internal void Refused()
    {
        _offered = null;
        if (_key is not null)
        {
            ring.Remove(_key);
            _key = null;
        }
        else if (_locked is { PublicKey: null })
        {
            log.Information(
                $"Skipped the key file {_shown}: the host does not take the key in "
                    + $"{ShownText.Of(_beside)}. If that is an old one: {Repair()}"
            );
        }
        _locked = null;
    }

    /// <summary>
    /// Clears a private key that nobody waits for now. The file then starts anew, with its questions.
    /// </summary>
    /// <returns>Whether there was one.</returns>
    internal bool Forget()
    {
        if (_key is null)
        {
            return false;
        }
        ring.Remove(_key);
        Restart();
        return true;
    }

    /// <summary>Lets <see cref="OfferAsync"/> read the file again.</summary>
    internal void Restart()
    {
        (_read, _key, _locked, _offered, _certificate) = (false, null, null, null, null);
        _beside = PublicKeyFile.PathFor(path);
    }

    private static string Repair() =>
        "\"ssh-keygen -y -f\" with the key file prints the right one.";

    private async Task<PublicKey?> ReadAsync()
    {
        if (Shared?.Find(path) is { } unlocked)
        {
            log.Information($"The key in {_shown} is unlocked already, for an earlier host");
            _key = unlocked;
            await ReadCertificateAsync().ConfigureAwait(false);
            return unlocked.PublicKey;
        }
        using var text = await KeyText.ReadAsync(path, os, timer.Token).ConfigureAwait(false);
        var (open, locked) = KeyReader.Read(text);
        CheckReaders(text.Readers);
        if (open is not null)
        {
            _key = ring.TryAdd(open) ? open : throw new OperationCanceledException();
        }
        await ReadCertificateAsync().ConfigureAwait(false);
        if (open is not null)
        {
            return open.PublicKey;
        }
        _locked = locked;
        if (locked!.PublicKey is { } shown)
        {
            return shown;
        }
        var (beside, reason) = await PublicKeyFile
            .ReadAsync(path, locked, os, timer.Token)
            .ConfigureAwait(false);
        LogUnused(PublicKeyFile.PathFor(path), reason);
        if (beside is not null)
        {
            return beside;
        }
        if (_certificate?.Key is { } certified && locked.CanBe(certified))
        {
            _beside = CertificateFile.PathFor(path);
            return certified;
        }
        _key = await AskAsync().ConfigureAwait(false);
        return _key?.PublicKey;
    }

    private async Task ReadCertificateAsync()
    {
        (_certificate, var reason) = await CertificateFile
            .ReadBesideAsync(path, timer.Now, os, timer.Token)
            .ConfigureAwait(false);
        LogUnused(CertificateFile.PathFor(path), reason);
    }

    private void LogUnused(string file, string? reason)
    {
        if (reason is not null)
        {
            log.Information($"Not used: {ShownText.Of(file)}. {ShownText.Of(reason)}");
        }
    }

    /// <summary>Tells the user when other accounts can read the file. The key is used all the same.</summary>
    private void CheckReaders(OtherReaders readers)
    {
        if (readers == OtherReaders.Some)
        {
            log.Warning($"Other accounts can read the key file {_shown}");
            questions.WarnReadableKeyFile(path);
        }
        else if (readers == OtherReaders.Unknown)
        {
            log.Information(
                $"Whether other accounts can read the key file {_shown} is not known: "
                    + "its file system stores no rights"
            );
        }
    }

    /// <summary>Asks for the passphrase until it fits; null when the user gives none.</summary>
    private async Task<PrivateKey?> AskAsync()
    {
        var locked = _locked!;
        _locked = null;
        var behind = Shared?.HostsBehind(path) ?? [];
        for (var attempt = 1; attempt <= MostAttempts; attempt++)
        {
            var asked = attempt;
#pragma warning disable CA2000 // The worker clears it, or the finally below.
            Secret passphrase;
            using (
                var text = await timer
                    .PauseAsync(wait => questions.PassphraseAsync(path, behind, asked, wait))
                    .ConfigureAwait(false)
            )
            {
                if (text is null)
                {
                    return null;
                }
                passphrase = Encode(text);
            }
#pragma warning restore CA2000
            var isTaken = false;
            try
            {
                var key = await timer
                    .PauseAsync(wait =>
                    {
                        isTaken = true;
                        return new ValueTask<PrivateKey>(
                            KeyUnlock.RunAsync(locked, passphrase, workers, ring, wait)
                        );
                    })
                    .ConfigureAwait(false);
                if (Shared?.TryKeep(path, key) == true)
                {
                    ring.GiveUp(key);
                }
                return key;
            }
            catch (WrongPassphraseException)
            {
                log.Information($"Wrong passphrase for {_shown}, attempt {attempt}");
            }
            finally
            {
                // The end of the login can come first; the worker then never sees it.
                if (!isTaken)
                {
                    passphrase.Dispose();
                }
            }
        }
        return null;
    }

    /// <summary>Runs a step; a file that cannot be used gives null and a line in the log.</summary>
    private async Task<T?> SkipOnFailureAsync<T>(Func<Task<T?>> step)
        where T : class
    {
        try
        {
            return await step().ConfigureAwait(false);
        }
        catch (Exception e) when (OsTraits.IsMissing(e))
        {
            log.Information($"Skipped the key file {_shown}: it does not exist");
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or NotSupportedException
                        // A system can refuse a curve or an algorithm by its own policy.
                        or CryptographicException
            )
        {
            log.Warning($"Skipped the key file {_shown}: {ShownText.Of(e.Message)}");
        }
        return null;
    }

    private static Secret Encode(SecretText text)
    {
        var secret = new Secret(Encoding.UTF8.GetByteCount(text.Span));
        try
        {
            Encoding.UTF8.GetBytes(text.Span, secret.Span);
            return secret;
        }
        catch
        {
            secret.Dispose();
            throw;
        }
    }
}
