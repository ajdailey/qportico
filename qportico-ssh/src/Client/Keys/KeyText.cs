using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>The text of a key file: a PEM block, or PuTTY's format. Disposing it clears the text.</summary>
internal sealed class KeyText : IDisposable
{
    /// <summary>The most bytes read from a key file. An RSA key of 16,384 bits needs 13 KB.</summary>
    internal const int LargestFile = 256 * 1024;

    private const string _begin = "-----BEGIN ";
    private const string _end = "-----END ";
    private const string _dashes = "-----";

    private readonly char[] _file;

    private KeyText(char[] file)
    {
        _file = file;
        if (file.AsSpan().StartsWith(PpkKey.Label))
        {
            Label = PpkKey.Label;
            Block = file;
            return;
        }
        for (var start = 0; ; start += _begin.Length)
        {
            var found = file.AsSpan(start).IndexOf(_begin);
            if (found < 0)
            {
                throw new InvalidDataException("It holds no private key in a known format.");
            }
            start += found;
            ReadOnlySpan<char> rest = file.AsSpan(start + _begin.Length);
            var end = rest.IndexOf(_dashes);
            if (end < 0 || !rest[..end].EndsWith("PRIVATE KEY"))
            {
                // A block such as "EC PARAMETERS" can come first.
                continue;
            }
            Label = rest[..end].ToString();
            Block = file.AsMemory(start);
            rest = rest[(end + _dashes.Length)..].TrimStart();
            HasLegacyCipher = rest.StartsWith("Proc-Type:");
            return;
        }
    }

    /// <summary>The block's type, for example <c>RSA PRIVATE KEY</c>, or <see cref="PpkKey.Label"/>.</summary>
    internal string Label { get; }

    /// <summary>The text from the start of the block to the end of the file, one character a byte.</summary>
    internal ReadOnlyMemory<char> Block { get; }

    /// <summary>True for OpenSSL's own encryption, named in lines before the data.</summary>
    internal bool HasLegacyCipher { get; }

    /// <summary>Whether other accounts can read the file, from its rights while it was read.</summary>
    internal OtherReaders Readers { get; private init; }

    /// <summary>Reads a file; one that another program writes is read once it is at rest.</summary>
    /// <exception cref="InvalidDataException">It is too large or holds no private key.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It cannot be read.</exception>
    internal static Task<KeyText> ReadAsync(string path, OsTraits os, CancellationToken cancel) =>
        new SteadyFile(path, LargestFile, os).UseAsync(
            () => os.OpenExisting(path, FileAccess.Read, os.Reader),
            (file, content) =>
                Task.FromResult(Create(content.Memory.Span, ReadersOf(os, file, path))),
            cancel
        );

    /// <summary>Decodes the data. The caller disposes it.</summary>
    /// <exception cref="InvalidDataException">The text is damaged.</exception>
    internal Secret Decode()
    {
        var body = Block.Span[(_begin.Length + Label.Length + _dashes.Length)..];
        var end = body.IndexOf($"{_end}{Label}{_dashes}");
        if (end < 0)
        {
            throw Damaged();
        }
        body = body[..end];
        if (HasLegacyCipher)
        {
            // An empty line ends the lines about the encryption.
            var data = body.IndexOf("\n\n");
            data = data < 0 ? body.IndexOf("\n\r\n") : data;
            body = data < 0 ? throw Damaged() : body[data..];
        }
        return Decode(body);
    }

    /// <summary>Decodes Base64 with line ends in it. The caller disposes the result.</summary>
    /// <exception cref="InvalidDataException">The text is damaged.</exception>
    internal static Secret Decode(ReadOnlySpan<char> text)
    {
        using var buffer = new Secret((text.Length / 4 * 3) + 3);
        return Convert.TryFromBase64Chars(text, buffer.Span, out var length)
            ? new Secret(buffer.Span[..length])
            : throw Damaged();
    }

    public void Dispose() => Clear(_file);

    private static void Clear(char[] text) =>
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text.AsSpan()));

    private static KeyText Create(ReadOnlySpan<byte> content, OtherReaders readers)
    {
        var text = GC.AllocateArray<char>(content.Length, pinned: true);
        try
        {
            Encoding.Latin1.GetChars(content, text);
            return new KeyText(text) { Readers = readers };
        }
        catch
        {
            Clear(text);
            throw;
        }
    }

    private static OtherReaders ReadersOf(OsTraits os, FileStream file, string path)
    {
        try
        {
            return os.ReadersOf(file, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The key is usable all the same, and nothing is known against its file.
            return OtherReaders.Unknown;
        }
    }

    private static InvalidDataException Damaged() => new("Its text is damaged.");
}
