using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Writes PuTTY's key format from the appendix of its manual. It shares no code with the reader except
/// BouncyCastle's Argon2. No file of the real tool is in the tests.
/// </summary>
internal sealed record PpkFile
{
    internal int Version { get; init; } = 3;
    internal required string Type { get; init; }
    internal required byte[] Public { get; init; }
    internal required byte[] Private { get; init; }

    /// <summary>Null writes a file without encryption.</summary>
    internal string? Passphrase { get; init; } = "mock-p\u00E4ssphrase";

    internal string Comment { get; init; } = "mock comment";
    internal string Derivation { get; init; } = "Argon2id";
    internal long Memory { get; init; } = 64;
    internal long Passes { get; init; } = 2;
    internal long Threads { get; init; } = 1;
    internal int Salt { get; init; } = 16;
    internal string LineEnd { get; init; } = "\n";

    /// <summary>Changes the text, for example a header, after the MAC was made.</summary>
    internal Func<string, string> Change { get; init; } = text => text;

    internal string Write()
    {
        var name = Passphrase is null ? "none" : "aes256-cbc";
        var salt = SaltBytes;
        // The padding to a whole block is random in real files, and part of the MAC.
        byte[] plain =
        [
            .. Private,
            .. RandomNumberGenerator.GetBytes(
                Passphrase is null ? 0 : (16 - (Private.Length % 16)) % 16
            ),
        ];
        var (key, vector, macKey) = Derive(salt);
        byte[] signed =
        [
            .. Text(Encoding.ASCII.GetBytes(Type)),
            .. Text(Encoding.ASCII.GetBytes(name)),
            .. Text(Encoding.UTF8.GetBytes(Comment)),
            .. Text(Public),
            .. Text(plain),
        ];
#pragma warning disable CA5350 // Version 2 of the format prescribes it.
        var mac =
            Version == 3 ? HMACSHA256.HashData(macKey, signed) : HMACSHA1.HashData(macKey, signed);
#pragma warning restore CA5350
        var data = plain;
        if (Passphrase is not null)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            data = aes.EncryptCbc(plain, vector, PaddingMode.None);
        }
        List<string> lines =
        [
            $"PuTTY-User-Key-File-{Version}: {Type}",
            $"Encryption: {name}",
            $"Comment: {Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(Comment))}",
            .. Lines("Public", Public),
        ];
        if (Version == 3 && Passphrase is not null)
        {
            lines.AddRange([
                $"Key-Derivation: {Derivation}",
                Invariant($"Argon2-Memory: {Memory}"),
                Invariant($"Argon2-Passes: {Passes}"),
                Invariant($"Argon2-Parallelism: {Threads}"),
                $"Argon2-Salt: {Convert.ToHexStringLower(salt)}",
            ]);
        }
        lines.AddRange(Lines("Private", data));
        lines.Add($"Private-MAC: {Convert.ToHexStringLower(mac)}");
        return Change(string.Join('\n', lines) + "\n")
            .Replace("\n", LineEnd, StringComparison.Ordinal);
    }

    /// <summary>The keys of the cipher and the MAC, for what <see cref="Write"/> wrote.</summary>
    internal (byte[] Key, byte[] MacKey) Keys
    {
        get
        {
            var (key, _, macKey) = Derive(SaltBytes);
            return (key, macKey);
        }
    }

    private byte[] SaltBytes => [.. Enumerable.Range(1, Salt).Select(each => (byte)each)];

    /// <summary>H0 of RFC 9106 Sec 3.2: whoever has it derives the keys without the passphrase.</summary>
    internal byte[] FirstHash
    {
        get
        {
            var typed = Encoding.UTF8.GetBytes(Passphrase!);
            var hash = new Blake2bDigest(512);
            uint[] costs = [(uint)Threads, 80, (uint)Memory, (uint)Passes, 0x13, (uint)Variant];
            Add([.. costs.SelectMany(BitConverter.GetBytes)]);
            foreach (var input in (byte[][])[typed, SaltBytes, [], []])
            {
                Add(BitConverter.GetBytes(input.Length));
                Add(input);
            }
            var result = new byte[64];
            hash.DoFinal(result, 0);
            return result;

            void Add(byte[] value) => hash.BlockUpdate(value, 0, value.Length);
        }
    }

    /// <summary>The number of the variant.</summary>
    private int Variant =>
        Derivation switch
        {
            "Argon2d" => 0,
            "Argon2i" => 1,
            _ => 2,
        };

    private Argon2Parameters Argon =>
        new Argon2Parameters.Builder(Variant)
            .WithVersion(0x13)
            .WithMemoryAsKB((int)Memory)
            .WithIterations((int)Passes)
            .WithParallelism((int)Threads)
            .WithSalt(SaltBytes)
            .Build();

    private (byte[] Key, byte[] Vector, byte[] MacKey) Derive(byte[] salt)
    {
        var passphrase = Encoding.UTF8.GetBytes(Passphrase ?? "");
        if (Version != 3)
        {
#pragma warning disable CA5350 // Version 2 of the format prescribes it.
            byte[] both =
            [
                .. SHA1.HashData([0, 0, 0, 0, .. passphrase]),
                .. SHA1.HashData([0, 0, 0, 1, .. passphrase]),
            ];
            return (
                both[..32],
                new byte[16],
                SHA1.HashData([.. "putty-private-key-file-mac-key"u8, .. passphrase])
            );
#pragma warning restore CA5350
        }
        // A test of a bound never gets as far as this work.
        if (
            Passphrase is null
            || Memory > 1_024
            || Passes > KeyMemoryFiles.ArgonPasses
            || Passes * Threads == 0
            || Memory < 8 * Threads
            || Salt < 8
        )
        {
            return (new byte[32], new byte[16], []);
        }
        var output = new byte[80];
        var argon = new Argon2BytesGenerator();
        argon.Init(Argon);
        argon.GenerateBytes(passphrase, output);
        return (output[..32], output[32..48], output[48..]);
    }

    private static IEnumerable<string> Lines(string field, byte[] data)
    {
        var lines = Convert.ToBase64String(data).Chunk(64).Select(line => new string(line));
        return lines.Prepend(Invariant($"{field}-Lines: {(data.Length + 47) / 48}"));
    }

    private static string Invariant(FormattableString text) =>
        text.ToString(CultureInfo.InvariantCulture);

    private static byte[] Text(byte[] value)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        return [.. length, .. value];
    }
}
