using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;
using LoginKeyFile = QPortico.Ssh.Client.Keys.KeyFile;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Searches the memory of another process for a mock key it has read, used and let go of. What is still found
/// is what the README of the module lists: copies that a library or the system makes.
/// </summary>
public sealed class KeyMemoryTests : IDisposable
{
    private const string _folderName = "QPORTICO_TEST_KEYS";
    private const int _mask = 0x5A5A;
    private const string _onlyLinux = "Only Linux shows a program the memory of its child.";
    private const byte _packets = 3;

    /// <summary>The most the other process gets for its arrays.</summary>
    private const long _heapLimit = 1L << 30;

    /// <summary>The key of a session, hidden as <see cref="Hide(byte[])"/> does.</summary>
    private const string _session = "session";

    /// <summary>A file of this name holds one of the four below. Without it each key is used.</summary>
    private const string _ending = "ending";

    /// <summary>The user types something else, and then nothing.</summary>
    private const string _wrong = "wrong";

    /// <summary>The user cancels the login in the middle of the derivation.</summary>
    private const string _canceled = "canceled";

    /// <summary>The collection comes behind the derivation.</summary>
    private const string _late = "late";

    /// <summary>Two hosts of one way use the key.</summary>
    private const string _shared = "shared";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The other process; runs only when named, by the test below.</summary>
    [Fact(Explicit = true)]
    public async Task Uses_a_key()
    {
        var folder = Environment.GetEnvironmentVariable(_folderName)!;
        using var parent = new Socket(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified
        );
        await parent.ConnectAsync(
            new UnixDomainSocketEndPoint(Path.Combine(folder, "signal")),
            CancellationToken.None
        );
        var signal = new byte[1];
        var ended = Path.Combine(folder, _ending);
        var ending = File.Exists(ended) ? File.ReadAllText(ended) : "";
        foreach (var path in Directory.GetFiles(folder, "*.key"))
        {
            await UseAsync(path, ending);
            await parent.SendAsync(signal, CancellationToken.None);
        }
        using var session = Talk(Path.Combine(folder, _session));
        var marker = File.ReadAllBytes(Path.Combine(folder, "marker"));
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        await parent.SendAsync(signal, CancellationToken.None);
        // The end of the parent ends this too.
        await parent.ReceiveAsync(signal, CancellationToken.None);
        GC.KeepAlive(marker);
        GC.KeepAlive(session);
    }

    /// <summary>
    /// Every format, encrypted and plain, each with a key of its own. A key that a jump host and the destination
    /// share leaves no more than that of one login.
    /// </summary>
    [Theory]
    [InlineData("rsa", false, "")]
    [InlineData("rsa", true, "")]
    [InlineData("ecdsa", false, "")]
    [InlineData("ecdsa", true, "")]
    [InlineData("ed25519", false, "")]
    [InlineData("ed25519", true, "")]
    [InlineData("rsa", false, _shared)]
    [InlineData("rsa", true, _shared)]
    [InlineData("ecdsa", false, _shared)]
    [InlineData("ecdsa", true, _shared)]
    [InlineData("ed25519", false, _shared)]
    [InlineData("ed25519", true, _shared)]
    public async Task A_key_leaves_only_the_copies_that_are_listed(
        string type,
        bool isPem,
        string ending
    )
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        File.WriteAllText(_folder.File(_ending), ending);
        var needles = new List<Needle>();
        foreach (var format in KeyMemoryFiles.Formats(type, isPem))
        {
            var passphrase = "mock-" + RandomNumberGenerator.GetHexString(20);
            var file = KeyMemoryFiles.Create(type, format, passphrase);
            KeyFiles.Write(_folder.File($"{format}.key"), file.Text);
            File.WriteAllText(_folder.File($"{format}.typed"), Hide(passphrase));
            foreach (var (name, number) in file.Numbers)
            {
                AddNumber(needles, $"{format}: {name}", number, file);
            }
            var typed = Encoding.UTF8.GetBytes(passphrase);
            AddText(needles, $"{format}: passphrase", typed);
            AddText(
                needles,
                $"{format}: passphrase in UTF-16",
                Encoding.BigEndianUnicode.GetBytes(passphrase)
            );
            needles.Add(
                new($"{format}: passphrase as typed", Encoding.Unicode.GetBytes(passphrase))
            );
            if (file.CipherKey.Length > 0)
            {
                AddText(needles, $"{format}: cipher key", file.CipherKey, Kept(format));
            }
            if (file.FirstHash is not null)
            {
                needles.Add(new($"{format}: first hash", file.FirstHash));
            }
            if (file.MacKey.Length > 0)
            {
                AddText(needles, $"{format}: MAC key", file.MacKey);
            }
            var line = file.SecretLine;
            needles.Add(new($"{format}: text", Encoding.ASCII.GetBytes(line)));
            needles.Add(new($"{format}: text in UTF-16", Encoding.Unicode.GetBytes(line)));
        }

        Assert.Empty(await SearchAsync(needles));
    }

    /// <summary>
    /// The first hash of a wrong passphrase is worth as much as the passphrase, which is often the right one of
    /// another file.
    /// </summary>
    [Theory]
    [InlineData(_wrong)]
    [InlineData(_canceled)]
    public async Task A_derivation_without_a_key_leaves_nothing(string ending)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        const string format = "ppk aes";
        var typed = "mock-" + RandomNumberGenerator.GetHexString(20);
        var file = PpkKeyTests.Create("ed25519") with
        {
            Passphrase = typed,
            Memory = CollectionInside.ArgonKilobytes,
            Passes = KeyMemoryFiles.ArgonPasses,
        };
        var (cipherKey, macKey) = file.Keys;
        var needles = new List<Needle> { new("first hash", file.FirstHash) };
        AddText(needles, "passphrase", Encoding.UTF8.GetBytes(typed));
        needles.Add(new("passphrase as typed", Encoding.Unicode.GetBytes(typed)));
        AddText(needles, "cipher key", cipherKey);
        AddText(needles, "MAC key", macKey);
        var written = ending == _wrong ? file with { Passphrase = "mock-other" } : file;
        KeyFiles.Write(_folder.File($"{format}.key"), written.Write());
        File.WriteAllText(_folder.File($"{format}.typed"), Hide(typed));
        File.WriteAllText(_folder.File(_ending), ending);

        Assert.Empty(await SearchAsync(needles));
    }

    /// <summary>Else a derivation that ends too soon would pass without the case it is there for. One format
    /// for each kind of derivation.</summary>
    [Theory]
    [InlineData("openssh aes")]
    [InlineData("ppk aes")]
    [InlineData("pkcs8 aes")]
    [InlineData("pkcs8 pkcs12")]
    [InlineData("legacy AES-256-CBC")]
    public async Task A_collection_after_the_derivation_fails_the_run(string format)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        const string passphrase = "mock-passphrase";
        KeyFiles.Write(
            _folder.File($"{format}.key"),
            KeyMemoryFiles.Create("ecdsa", format, passphrase).Text
        );
        File.WriteAllText(_folder.File($"{format}.typed"), Hide(passphrase));
        File.WriteAllText(_folder.File(_ending), _late);

        var e = await Record.ExceptionAsync(() => SearchAsync([]));

        Assert.Contains(
            $"The collection was not inside the derivation of \"{format}\".",
            Assert.IsType<Xunit.Sdk.FailException>(e).Message,
            StringComparison.Ordinal
        );
    }

    /// <summary>
    /// A session that is open has each half of its key once, in our buffer, whatever the garbage collector moved between two packets. One
    /// that has ended has none.
    /// </summary>
    [Fact]
    public async Task A_session_has_its_ChaCha20_key_only_in_our_buffers()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), _onlyLinux);
        var key = RandomNumberGenerator.GetBytes(64);
        File.WriteAllText(_folder.File(_session), Hide(key));
        var needles = new List<Needle>();
        AddText(needles, "packet key", key[..32]);
        AddText(needles, "length key", key[32..]);
        // BouncyCastle's: it takes the MAC's key only in this form. No other packet has the same.
        AddText(needles, "MAC key", MacKey(key[..32], _packets - 1), MemorySearch.Array(32));

        var found = await SearchAsync(needles);

        Assert.Equal(1, found.GetValueOrDefault("packet key"));
        Assert.Equal(1, found.GetValueOrDefault("length key"));
        Assert.Equal(2, found.Count);
    }

    /// <summary>In the orders of bytes that the libraries use: high first, low first, and words of 4 bytes.</summary>
    /// <param name="needles">Gets the number.</param>
    /// <param name="name">Its name.</param>
    /// <param name="number">The number.</param>
    /// <param name="file">The file it is from.</param>
    private static void AddNumber(
        List<Needle> needles,
        string name,
        byte[] number,
        KeyMemoryFile file
    )
    {
        // The middle: a freed block loses its first bytes.
        var middle = (number.Length / 2) - 8;
        var low = number.Reverse().ToArray();
        var words = number.Chunk(4).SelectMany(each => each.Reverse()).ToArray();
        var high = number[middle..(middle + 16)];
        // OpenSSL's: the decoders it tries on an RSA key free their data without clearing it.
        var document = file.Document;
        Owner[] decoders = document is null
            ? []
            : [MemorySearch.Document(document, document.AsSpan().IndexOf(high))];
        // OpenSSL's: the parameters it hands an ECDSA key over with, which name the curve.
        Owner[] parameters = name.EndsWith(": number", StringComparison.Ordinal)
            ? [MemorySearch.Beside("prime256v1"u8.ToArray())]
            : [];
        // OpenSSL's on ARM: working memory, in which nothing beside the number tells whose it is.
        Owner[] working =
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            && name.EndsWith(": inverse of q", StringComparison.Ordinal)
                ? [(_, _, _) => true]
                : [];
        needles.Add(
            new(name, high, decoders)
            {
                Forms =
                [
                    .. document is null ? (Form[])[] : [new("PKCS #8", document)],
                    .. file.PrivatePart is null
                        ? (Form[])[]
                        : [new("private part of the file", file.PrivatePart)],
                ],
            }
        );
        needles.Add(
            new($"{name}, low byte first", low[middle..(middle + 16)], [.. parameters, .. working])
        );
        needles.Add(new($"{name}, in words", words[(middle & ~3)..((middle & ~3) + 16)]));
    }

    /// <summary>As it is, in the words of a hash, and under the two pads of HMAC.</summary>
    private static void AddText(
        List<Needle> needles,
        string name,
        byte[] text,
        params Owner[] owners
    )
    {
        needles.Add(new(name, text, owners));
        needles.Add(new($"{name}, in words", Words(text)));
        foreach (var pad in (byte[])[0x36, 0x5C])
        {
            var masked = text.Select(each => (byte)(each ^ pad)).ToArray();
            needles.Add(new($"{name}, pad {pad:X2}", masked));
            needles.Add(new($"{name}, pad {pad:X2} in words", Words(masked)));
        }
    }

    private static byte[] Words(byte[] text) =>
        [.. text.Take(24).Chunk(4).SelectMany(each => each.Reverse())];

    /// <summary>BouncyCastle's: it decrypts DES, and takes the key only in this form.</summary>
    private static Owner[] Kept(string format) =>
        format.EndsWith(" DES-CBC", StringComparison.Ordinal) ? [MemorySearch.Array(8)] : [];

    /// <summary>The first 32 bytes of the stream of a packet.</summary>
    private static byte[] MacKey(byte[] key, byte sequence)
    {
        var stream = new ChaChaEngine(20);
        byte[] nonce = [0, 0, 0, 0, 0, 0, 0, sequence];
        stream.Init(true, new ParametersWithIV(new KeyParameter(key), nonce));
        var result = new byte[32];
        stream.ProcessBytes(result, result);
        return result;
    }

    /// <summary>
    /// Sends and receives packets, with a collection between two, and ends the receiver. That moves the engines, and
    /// leaves the old bytes. None is within a packet: that one leaves the key, as the README lists.
    /// </summary>
    /// <returns>The sender, still open; null without a file.</returns>
    private static ChaChaCipher? Talk(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        using var key = new Secret(64);
        Show(File.ReadAllText(path), key.Span);
        var sender = new ChaChaCipher(key.Span);
        using var receiver = new ChaChaCipher(key.Span);
        var buffer = new byte[PacketCipher.BufferSize];
        for (var sequence = 0u; sequence < _packets; sequence++)
        {
            "mock"u8.CopyTo(buffer.AsSpan(PacketCipher.PayloadStart));
            var length = sender.Seal(sequence, buffer, 4);
            CollectionInside.Move();
            receiver.Receive(sequence, buffer.AsSpan(0, length), out _);
            CollectionInside.Move();
        }
        return sender;
    }

    /// <summary>Uses a key as a login does: reads it, asks for the passphrase, signs, and clears all.</summary>
    private static async Task UseAsync(string path, string ending)
    {
        using var cancel = new CancellationTokenSource();
        var collection = new CollectionInside(
            Path.GetFileNameWithoutExtension(path),
            ending == _late
        )
        {
            Collected = ending == _canceled ? cancel.Cancel : null,
        };
        var questions = 0;
        var log = new TestLog();
        using var ring = new Ssh.Client.Keys.KeyRing();
        await using var workers = new TestWorkers(log);
        using var timer = new LoginTimer(TestSettings.Bound, TimeProvider.System, cancel.Token);
        var asked = new Questions
        {
            Passphrase = _ =>
            {
                collection.Asked();
                return Task.FromResult(questions++ == 0 ? Typed(path) : null);
            },
        };
        var jump = new SshTarget("jump", "mock")
        {
            KnownHosts = [],
            Credentials = [new SshKeyFileCredential(path)],
        };
        using var shared = new Ssh.Client.Keys.SharedKeys(
            ending == _shared ? jump with { Host = "last", Route = new SshJump(jump) } : jump
        );
        var file = Open(ring);
        await file.OfferAsync();
        if (ending == _canceled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await file.UnlockAsync()
            );
            await collection.CheckAsync();
            return;
        }
        var key = await file.UnlockAsync();
        await collection.CheckAsync();
        Assert.Equal(ending == _wrong, key is null);
        for (var i = 0; i < 3 && key is not null; i++)
        {
            KeyFiles.Signs(key);
        }
        if (ending != _shared)
        {
            return;
        }
        // The login on the jump host ends, and the one on the destination starts.
        ring.Dispose();
        shared.LoggedIn(jump);
        using var next = new Ssh.Client.Keys.KeyRing();
        file = Open(next);
        await file.OfferAsync();
        KeyFiles.Signs((await file.UnlockAsync())!);
        Assert.InRange(questions, 0, 1);

        LoginKeyFile Open(Ssh.Client.Keys.KeyRing owner) =>
            new(path, asked, timer, workers.Workers, owner, log, OsTraits.Current)
            {
                Shared = shared,
            };
    }

    /// <summary>The other process reads the passphrase from a file, and the search must not find that.</summary>
    private static string Hide(string passphrase) =>
        string.Concat(passphrase.Select(each => $"{each ^ _mask:X4}"));

    private static string Hide(byte[] key) =>
        Convert.ToHexString([.. key.Select(each => (byte)(each ^ (_mask & 0xFF)))]);

    /// <summary>Undoes <see cref="Hide(byte[])"/>.</summary>
    private static void Show(string hidden, Span<byte> key)
    {
        for (var i = 0; i < key.Length; i++)
        {
            var value = byte.Parse(
                hidden.AsSpan(2 * i, 2),
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture
            );
            key[i] = (byte)(value ^ (_mask & 0xFF));
        }
    }

    private static SecretText Typed(string path)
    {
        var hidden = File.ReadAllText(Path.ChangeExtension(path, "typed"));
        var text = GC.AllocateArray<char>(hidden.Length / 4, pinned: true);
        for (var i = 0; i < text.Length; i++)
        {
            text[i] = (char)(
                int.Parse(
                    hidden.AsSpan(4 * i, 4),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture
                ) ^ _mask
            );
        }
        var secret = new SecretText(text);
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text.AsSpan()));
        return secret;
    }

    /// <summary>Runs the other process and returns what is found and belongs to nothing that is listed.</summary>
    private async Task<Dictionary<string, int>> SearchAsync(List<Needle> needles)
    {
        var marker = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(_folder.File("marker"), marker);
        needles.Add(new("marker", marker));
        using var listener = SpecialFiles.MakeSocket(_folder.File("signal"));
        listener.Listen();
        // The process is killed, so what it leaves in its temp folder goes with ours.
        var temp = Directory.CreateDirectory(_folder.File("temp")).FullName;
        var start = ChildTest.Program(typeof(KeyMemoryTests), nameof(Uses_a_key));
        start.Environment[_folderName] = _folder.Path;
        foreach (var (name, value) in ChildTest.Temporary(temp))
        {
            start.Environment[name] = value;
        }
        // One heap for all threads, which the system names.
        start.Environment["MALLOC_ARENA_MAX"] = "1";
        start.Environment["DOTNET_GCHeapHardLimit"] = $"{_heapLimit:X}";
        await using var child = ChildProcess.Start(start);
        using var signal = await child.Until(listener.AcceptAsync(CancellationToken.None).AsTask());
        // One signal for each key, so that the bound is for one, and one when all is let go of.
        var signals = Directory.GetFiles(_folder.Path, "*.key").Length + 1;
        for (var i = 0; i < signals; i++)
        {
            await child.Until(ReceiveAsync(signal));
        }
        var found = MemorySearch.Run(child.Id, needles);
        // The search finds what is there.
        Assert.True(found.Remove("marker"));
        return found;

        // The end of the child closes its socket, and the wait for the child reports that.
        static async Task ReceiveAsync(Socket signal)
        {
            if (await signal.ReceiveAsync(new byte[1], CancellationToken.None) == 0)
            {
                await Task.Delay(Timeout.Infinite, CancellationToken.None);
            }
        }
    }
}
