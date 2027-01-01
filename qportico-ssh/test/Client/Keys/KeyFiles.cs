using System.Text;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Reads key files as a login does, with a mock passphrase.</summary>
internal static class KeyFiles
{
    /// <summary>A file of <c>data</c>.</summary>
    internal static string Data(params string[] names) =>
        Path.Combine([AppContext.BaseDirectory, "data", .. names]);

    internal static Task<KeyText> ReadTextAsync(string path) =>
        KeyText.ReadAsync(path, OsTraits.Current, CancellationToken.None).Bounded();

    /// <summary>Writes a key file as a careful user has it: other accounts cannot read it.</summary>
    internal static void Write(string path, string text)
    {
        File.WriteAllText(path, text);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>Writes a file and reads it.</summary>
    internal static async Task<KeyText> ReadTextAsync(TemporaryFolder folder, string text)
    {
        var path = folder.File("key");
        // One byte for each character, so that a test can place any byte.
        await File.WriteAllBytesAsync(path, Encoding.Latin1.GetBytes(text));
        return await ReadTextAsync(path);
    }

    /// <summary>Reads a key; the passphrase counts only for an encrypted one.</summary>
    internal static PrivateKey Read(KeyText text, string passphrase)
    {
        var (open, locked) = KeyReader.Read(text);
        return open ?? Unlock(locked!, passphrase);
    }

    internal static PrivateKey Unlock(LockedKey locked, string passphrase)
    {
        using var secret = new Secret(Encoding.UTF8.GetBytes(passphrase));
        return locked.Unlock(secret, null, CancellationToken.None);
    }

    /// <summary>Whether a key signs so that its public key, or a given one, verifies it.</summary>
    internal static bool Signs(PrivateKey key, PublicKey? publicKey = null)
    {
        publicKey ??= key.PublicKey;
        var algorithm = publicKey.Rsa is null ? publicKey.Type : "rsa-sha2-256";
        var data = "mock data"u8.ToArray();
        Signatures.Verify(publicKey, algorithm, data, key.Sign(algorithm, data));
        return true;
    }
}
