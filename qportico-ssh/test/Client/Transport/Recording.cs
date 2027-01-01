using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// A connection to a real host up to the accepted login service, with our random numbers.
/// <c>TESTING.md</c> says how to make new ones.
/// </summary>
/// <param name="Host">The host's version line.</param>
/// <param name="KeyExchange">The key exchange, the only one offered; likewise the next three.</param>
/// <param name="HostKey">The algorithm of the host's signature.</param>
/// <param name="Cipher">The cipher.</param>
/// <param name="Mac">The MAC; null when the cipher has its own tag.</param>
/// <param name="Cookie">The random bytes of our <c>KEXINIT</c>.</param>
/// <param name="Keys">The parts of our key pair, for <see cref="RecordedKeys"/>.</param>
/// <param name="Sent">Everything we sent.</param>
/// <param name="Received">Everything the host sent, up to the accepted service.</param>
internal sealed record Recording(
    string Host,
    string KeyExchange,
    string HostKey,
    string Cipher,
    string? Mac,
    string Cookie,
    string[] Keys,
    string Sent,
    string Received
)
{
    internal static IEnumerable<string> Files =>
        Directory
            .EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "data", "exchanges"))
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Order();

    /// <summary>The offer it was made with.</summary>
    internal Offers Offers =>
        (HostKey == "ssh-rsa" ? Offers.Create(allowWeak: true) : new Offers()) with
        {
            KeyExchanges = [KeyExchange],
            HostKeys = [HostKey],
            Ciphers = [Cipher],
            Macs = Mac is null ? new Offers().Macs : [Mac],
        };

    internal static Recording Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "data", "exchanges", $"{name}.json");
        return JsonSerializer.Deserialize(
            File.ReadAllBytes(path),
            RecordingFormat.Default.Recording
        )!;
    }

    /// <summary>Connects to a host and writes the connection to a file.</summary>
    internal static async Task MakeAsync(
        int port,
        string path,
        string keyExchange,
        string hostKey,
        string cipher,
        string? mac
    )
    {
        var cookie = RandomBytes.Create(KeyExchangeInit.CookieLength);
        var recording = new Recording(
            "",
            keyExchange,
            hostKey,
            cipher,
            mac,
            Convert.ToHexStringLower(cookie),
            RecordedKeys.Create(keyExchange),
            "",
            ""
        );
        var dialed = await new Dialer(new TestLog(), TimeProvider.System)
            .DialAsync("127.0.0.1", port, TestSettings.Bound, CancellationToken.None)
            .Bounded();
        await using var recorder = new Recorder(dialed.Stream);
        await using var attempt = recording.Attempt(recorder);
        await attempt.ExchangeAsync().Bounded();
        await attempt.RequestServiceAsync().Bounded();
        var received = recorder.Received.ToArray();
        recording = recording with
        {
            Host = Encoding.ASCII.GetString(received, 0, received.AsSpan().IndexOf("\r\n"u8)),
            Sent = Convert.ToHexStringLower(recorder.Sent.ToArray()),
            Received = Convert.ToHexStringLower(received),
        };
        await using var file = new FileStream(path, FileMode.CreateNew);
        await JsonSerializer.SerializeAsync(file, recording, RecordingFormat.Default.Recording);
    }

    /// <summary>Our side, with the recorded random numbers.</summary>
    /// <param name="stream">The connection.</param>
    /// <param name="version">Our version line, when it is not the one of today.</param>
    internal Attempt Attempt(Stream stream, byte[]? version = null) =>
        new(stream, Offers)
        {
            Cookie = Convert.FromHexString(Cookie),
            CreateAgreement = name => RecordedKeys.Restore(name, Keys),
            OurVersion = version,
        };

    /// <summary>Notes what goes through a stream.</summary>
    private sealed class Recorder(Stream inner) : MemoryStream
    {
        internal MemoryStream Sent { get; } = new();

        internal MemoryStream Received { get; } = new();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            var count = await inner.ReadAsync(buffer, cancellationToken);
            Received.Write(buffer.Span[..count]);
            return count;
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            Sent.Write(buffer.Span);
            return inner.WriteAsync(buffer, cancellationToken);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, NewLine = "\n")]
[JsonSerializable(typeof(Recording))]
internal sealed partial class RecordingFormat : JsonSerializerContext;
