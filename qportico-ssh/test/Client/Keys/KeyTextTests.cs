using System.Text;
using QPortico.Core.IO;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

public sealed class KeyTextTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// Another program writes the file again while it is read. A half of it must never end as a wrong
    /// passphrase.
    /// </summary>
    [Fact]
    public async Task A_file_rewritten_during_the_read_is_read_whole()
    {
        var path = _folder.File("key");
        var file = Vectors.Load("key_files").Single(each => each.Text("cipher") == "aes128-ctr");
        var whole = file.Text("file");
        File.WriteAllText(path, whole[..100]);
        Action[] steps =
        [
            () => File.WriteAllText(path, whole[..300]),
            () => File.WriteAllText(path, whole),
        ];
        var left = new Queue<Action>(steps);
        SteadyFile.PartRead.Value = () =>
        {
            if (left.TryDequeue(out var step))
            {
                step();
            }
        };

        using var text = await KeyFiles.ReadTextAsync(path);

        Assert.Empty(left);
        KeyFiles.Read(text, file.Text("passphrase")).Dispose();
    }

    /// <summary>A cut file at rest, at every place, is damaged before a question is asked.</summary>
    [Theory]
    [InlineData("key_files", 3)]
    [InlineData("key_files", 14)]
    [InlineData("key_files", 16)]
    [InlineData("pem_files", 2)]
    [InlineData("pem_files", 7)]
    [InlineData("pem_files", 9)]
    [InlineData("ppk", 0)]
    public async Task A_cut_file_is_damaged_before_the_question(string source, int index)
    {
        var whole = (
            source == "ppk"
                ? PpkKeyTests.Create("ed25519").Write()
                : Vectors.Load(source)[index].Text("file")
        ).TrimEnd();
        for (var length = 0; length < whole.Length; length++)
        {
            var cut = length;
            var e = await Record.ExceptionAsync(async () =>
            {
                using var text = await KeyFiles.ReadTextAsync(_folder, whole[..cut]);
                KeyReader.Read(text);
            });
            Assert.True(
                e is InvalidDataException or NotSupportedException,
                $"Cut after {length}: {e}"
            );
        }
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused()
    {
        var most = "-----BEGIN RSA PRIVATE KEY-----".PadRight(KeyText.LargestFile);
        (await KeyFiles.ReadTextAsync(_folder, most)).Dispose();

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            KeyFiles.ReadTextAsync(_folder, most + " ")
        );
    }

    [Fact]
    public async Task The_text_and_the_data_are_cleared()
    {
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            Vectors.Load("key_files")[0].Text("file")
        );
        var block = text.Block;
        using var watch = new SecretWatch();
        text.Decode().Dispose();
        Assert.Equal(2, watch.Made.Count);
        Assert.False(watch.HoldsAnything);

        text.Dispose();

        Assert.False(block.Span.ContainsAnyExcept('\0'));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ssh-ed25519 AAAA mock")]
    [InlineData("-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----")]
    [InlineData("-----BEGIN PRIVATE KEY")]
    public async Task A_file_without_a_private_key_is_refused(string content) =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            KeyFiles.ReadTextAsync(_folder, content)
        );

    /// <summary>
    /// Random damage to files of each format. Unlocking a damaged one can be a wrong passphrase;
    /// reading it cannot.
    /// </summary>
    [Theory]
    [InlineData("key_files")]
    [InlineData("pem_files")]
    [InlineData("ppk")]
    public async Task Random_damage_gives_only_named_failures(string source)
    {
        byte[][] samples =
            source == "ppk"
                ?
                [
                    .. ((string[])["ed25519", "nistp256", "rsa"]).Select(type =>
                        Bytes(PpkKeyTests.Create(type).Write())
                    ),
                    Bytes((PpkKeyTests.Create("nistp521") with { Version = 2 }).Write()),
                    Bytes((PpkKeyTests.Create("ed25519") with { Passphrase = null }).Write()),
                ]
                : [.. Vectors.Load(source).Select(each => Bytes(each.Text("file")))];
        var mutator = new Mutator(Mutator.Seed, samples);
        var path = _folder.File("key");
        // A case costs a file and often a signature check of the numbers.
        for (var i = 0; i < Mutator.Cases / 50; i++)
        {
            var bytes = mutator.Next();
            File.WriteAllBytes(path, bytes);
            LockedKey? locked = null;
            var e = await Record.ExceptionAsync(async () =>
            {
                using var text = await KeyFiles.ReadTextAsync(path);
                (var open, locked) = KeyReader.Read(text);
                open?.Dispose();
            });
            Assert.True(
                e is null or InvalidDataException or NotSupportedException,
                $"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}"
            );
            // Only the cheap ones; a changed count of rounds can cost seconds.
            if (locked is null or OpenSshKey || i % 10 != 0)
            {
                continue;
            }
            e = Record.Exception(() => KeyFiles.Unlock(locked, "mock-p\u00E4ssphrase").Dispose());
            Assert.True(
                e
                    is null
                        or InvalidDataException
                        or NotSupportedException
                        or WrongPassphraseException,
                $"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}"
            );
        }
    }

    /// <summary>
    /// The parser of the decrypted data sees damage only from someone with the passphrase; it must
    /// hold all the same.
    /// </summary>
    [Fact]
    public async Task Random_damage_inside_the_text_gives_only_named_failures()
    {
        var samples = new List<byte[]>();
        foreach (var file in Vectors.Load("key_files").Take(3))
        {
            using var text = await KeyFiles.ReadTextAsync(_folder, file.Text("file"));
            using var data = text.Decode();
            samples.Add(data.Span.ToArray());
        }
        var mutator = new Mutator(Mutator.Seed, samples);
        for (var i = 0; i < Mutator.Cases / 50; i++)
        {
            var bytes = mutator.Next();
            using var text = await KeyFiles.ReadTextAsync(
                _folder,
                System.Security.Cryptography.PemEncoding.WriteString("OPENSSH PRIVATE KEY", bytes)
            );
            using var watch = new SecretWatch();
            PrivateKey? open = null;
            var e = Record.Exception(() => open = KeyReader.Read(text).Open);
            open?.Dispose();
            Assert.True(
                e is null or InvalidDataException or NotSupportedException,
                $"Case {i} of seed {Mutator.Seed}, {Convert.ToHexString(bytes)}: {e}"
            );
            Assert.False(watch.HoldsAnything);
        }
    }

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);
}
