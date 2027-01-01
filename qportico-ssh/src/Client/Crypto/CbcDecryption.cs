using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Decrypts key files in CBC mode with .NET. BouncyCastle keeps copies of the key that nothing clears.
/// </summary>
internal static class CbcDecryption
{
    private const int _tripleDesKey = 24;

    /// <summary>Decrypts whole blocks in place with AES.</summary>
    internal static void Aes(ReadOnlySpan<byte> key, ReadOnlySpan<byte> vector, Span<byte> data)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.SetKey(key);
        aes.DecryptCbc(data, vector, data, PaddingMode.None);
    }

    /// <summary>
    /// Decrypts whole blocks in place with 3DES. A key set on the object would be copied for each call and not
    /// cleared; one given with <c>CreateDecryptor</c> goes to the system as it is.
    /// </summary>
    /// <param name="key">24 bytes, or 16 of which the first 8 count as the last too.</param>
    /// <param name="vector">One block.</param>
    /// <param name="data">Whole blocks.</param>
    internal static void TripleDes(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> vector,
        Span<byte> data
    )
    {
        using var whole = new Secret(_tripleDesKey);
        key.CopyTo(whole.Span);
        key[..(_tripleDesKey - key.Length)].CopyTo(whole.Span[key.Length..]);
#pragma warning disable CA5350 // The user's file has it; nothing is encrypted with it here.
        using var cipher = TripleDES.Create();
#pragma warning restore CA5350
        cipher.Mode = CipherMode.CBC;
        cipher.Padding = PaddingMode.None;
        // The older ways derive the vector from the passphrase too.
        using var start = new Secret(vector);
        using var decryptor = cipher.CreateDecryptor(whole.Array, start.Array);
        var encrypted = data.ToArray();
        using var plain = new Secret(data.Length);
        var written = decryptor.TransformBlock(encrypted, 0, encrypted.Length, plain.Array, 0);
        if (written != plain.Length)
        {
            throw new CryptographicException("The system held a block back.");
        }
        plain.Span.CopyTo(data);
    }

    /// <summary>Returns the length of the data without its padding (RFC 8018 Sec 6.1.1).</summary>
    /// <param name="data">Decrypted whole blocks.</param>
    /// <param name="block">The bytes of a block.</param>
    /// <returns>Null when the padding is not whole.</returns>
    internal static int? LengthWithoutPadding(ReadOnlySpan<byte> data, int block)
    {
        if (data.IsEmpty)
        {
            return null;
        }
        var count = data[^1];
        return
            count >= 1
            && count <= block
            && count <= data.Length
            && data[^count..].IndexOfAnyExcept(count) < 0
            ? data.Length - count
            : null;
    }
}
