using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// A host a test plays: it calls the steps of the key exchanges in order and adds or leaves out what it
/// likes. It is made of our own parts, so it cannot show an error both sides share; the recorded
/// exchanges and the real servers do.
/// </summary>
internal sealed class ScriptedHost : IDisposable
{
    private readonly DuplexStream _stream;
    private readonly PacketReader _reader;
    private readonly PacketSender _sender;
    private ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private byte[] _clientVersion = [];
    private byte[] _clientInit = [];
    private byte[] _hostInit = [];
    private KeyDerivation? _keys;
    private Secret? _shared;
    private byte[]? _sessionId;

    internal ScriptedHost(int chunk = int.MaxValue, int room = int.MaxValue)
    {
        (Near, _stream) = DuplexStream.Create(chunk, room);
        _reader = new PacketReader(_stream);
        _sender = new PacketSender(_stream);
    }

    /// <summary>The client's end of the connection.</summary>
    internal DuplexStream Near { get; }

    /// <summary>What it offers.</summary>
    internal KeyExchangeInit Init { get; set; } =
        new()
        {
            Cookie = new byte[KeyExchangeInit.CookieLength],
            KeyExchanges = ["curve25519-sha256", "kex-strict-s-v00@openssh.com"],
            HostKeys = ["ecdsa-sha2-nistp256"],
            CiphersToHost = ["aes256-ctr"],
            CiphersToClient = ["aes256-ctr"],
            MacsToHost = ["hmac-sha2-256"],
            MacsToClient = ["hmac-sha2-256"],
            CompressionToHost = ["none"],
            CompressionToClient = ["none"],
        };

    /// <summary>Whether it starts its numbers at 0 with new keys.</summary>
    internal bool Strict { get; init; } = true;

    /// <summary>The key exchange it takes part in.</summary>
    internal string KeyExchange { get; init; } = "curve25519-sha256";

    /// <summary>The key or certificate it has shown.</summary>
    internal byte[] PublicKey { get; private set; } = [];

    /// <summary>The identifier of the session, which login signatures cover.</summary>
    internal byte[] SessionId => _sessionId!;

    /// <summary>The signature it has sent.</summary>
    internal byte[] Signature { get; private set; } = [];

    /// <summary>The bytes of the client's packets under the current key.</summary>
    internal long Received => _reader.Traffic.Bytes;

    /// <summary>What it shows in place of its own key, with which it signs.</summary>
    internal byte[]? ShownKey { get; set; }

    /// <summary>An RSA key it has in place of the ECDSA one; the test disposes it.</summary>
    internal RSA? Rsa { get; init; }

    /// <summary>The algorithm it signs with when it has an RSA key.</summary>
    internal string RsaAlgorithm { get; init; } = "rsa-sha2-256";

    /// <summary>Its own key.</summary>
    internal byte[] OwnKey
    {
        get
        {
            if (Rsa?.ExportParameters(includePrivateParameters: false) is { } numbers)
            {
                return KeyBlobs.Rsa(numbers.Exponent!, numbers.Modulus!);
            }
            var point = _key.ExportParameters(includePrivateParameters: false).Q;
            return KeyBlobs.Ecdsa("nistp256", [4, .. point.X!, .. point.Y!]);
        }
    }

    /// <summary>Changes the public value before it is signed and sent.</summary>
    internal Func<byte[], byte[]> ChangeValue { get; set; } = value => value;

    /// <summary>Changes the encoded signature.</summary>
    internal Func<byte[], byte[]> ChangeSignature { get; init; } = signature => signature;

    /// <summary>Changes the hash before it is signed.</summary>
    internal Func<byte[], byte[]> ChangeHash { get; set; } = hash => hash;

    /// <summary>The whole exchange as an honest host does it, and the accepted login service.</summary>
    internal async Task PlayAsync()
    {
        await StartAsync();
        await ReplyAsync();
        await NewKeysAsync();
        await AcceptAsync();
    }

    /// <summary>Version lines and both <c>KEXINIT</c>s.</summary>
    /// <param name="before">Messages sent before its own <c>KEXINIT</c>.</param>
    internal async Task StartAsync(params byte[][] before)
    {
        await GreetAsync();
        foreach (var message in before)
        {
            await SendAsync(message);
        }
        await SendInitAsync();
        await ReadInitAsync();
    }

    internal Task SendInitAsync()
    {
        _hostInit = Wired.Bytes((ref writer) => Init.Write(ref writer));
        return SendAsync(_hostInit);
    }

    internal async Task ReadInitAsync() => TakeInit(await ReadAsync(MessageType.KeyExchangeInit));

    /// <summary>Notes a <c>KEXINIT</c> of the client that <see cref="ReadAnyAsync"/> has read.</summary>
    internal void TakeInit(byte[] init) => _clientInit = init;

    /// <summary>What the client's last <c>KEXINIT</c> offers.</summary>
    internal KeyExchangeInit ClientInit => KeyExchangeInit.Parse(_clientInit);

    /// <summary>The random bytes of the client's last <c>KEXINIT</c>.</summary>
    internal string ClientCookie =>
        Convert.ToHexString(_clientInit.AsSpan(1, KeyExchangeInit.CookieLength));

    /// <summary>Asks for new keys and makes them.</summary>
    internal async Task RenewAsync()
    {
        await SendInitAsync();
        await ReadInitAsync();
        await ReplyAsync();
        await NewKeysAsync();
    }

    /// <summary>Makes new keys because the client asks for them.</summary>
    internal async Task AnswerAsync()
    {
        await ReadInitAsync();
        await SendInitAsync();
        await ReplyAsync();
        await NewKeysAsync();
    }

    internal async Task GreetAsync()
    {
        await SendRawAsync("SSH-2.0-Mock\r\n"u8.ToArray());
        await ReadVersionAsync();
    }

    /// <summary>Reads the client's version line. Until the host sends its own, the client writes nothing more.</summary>
    internal async Task ReadVersionAsync()
    {
        var line = new List<byte>();
        var one = new byte[1];
        while (await _stream.ReadAsync(one).AsTask().Bounded() == 1 && one[0] != '\n')
        {
            line.Add(one[0]);
        }
        _clientVersion = [.. line.SkipLast(1)];
    }

    /// <summary>Reads the client's value and answers with its own, the key and the signature.</summary>
    internal async Task ReplyAsync()
    {
        var message = await ReadAsync(MessageType.ExchangeInit);
        var client = new WireReader(message.AsSpan(1)).ReadString().ToArray();
        using var agreement = KeyAgreement.Create(KeyExchange);
        var value = ChangeValue(agreement.PublicValue.ToArray());
        _shared?.Dispose();
        // The host's half of a hybrid is another computation; a test only sends a wrong value there.
        _shared = KeyExchange.Contains("x25519-sha", StringComparison.Ordinal)
            ? new Secret(1)
            : agreement.Agree(client);
        PublicKey = ShownKey ?? OwnKey;
        var hash = agreement.ExchangeHash(
            new ExchangeRecord
            {
                ClientVersion = _clientVersion,
                HostVersion = "SSH-2.0-Mock"u8,
                ClientInit = _clientInit,
                HostInit = _hostInit,
                HostKey = PublicKey,
                ClientValue = client,
                HostValue = value,
            },
            _shared
        );
        _sessionId ??= hash;
        _keys = agreement.DeriveKeys(_shared, hash, _sessionId);
        Signature = ChangeSignature(Sign(ChangeHash(hash)));
        await SendAsync([MessageType.ExchangeReply, .. Wired.Strings(PublicKey, value, Signature)]);
    }

    private byte[] Sign(byte[] hash)
    {
        if (Rsa is not null)
        {
            var name = RsaAlgorithm switch
            {
                "ssh-rsa" => HashAlgorithmName.SHA1,
                "rsa-sha2-512" => HashAlgorithmName.SHA512,
                _ => HashAlgorithmName.SHA256,
            };
            return KeyBlobs.Signature(RsaAlgorithm, KeyBlobs.SignRsa(Rsa, name, hash));
        }
        var signed = _key.SignData(
            hash,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation
        );
        return KeyBlobs.Signature(
            "ecdsa-sha2-nistp256",
            [.. Wired.Number(signed.AsSpan(0, 32)), .. Wired.Number(signed.AsSpan(32))]
        );
    }

    /// <summary>Sends its <c>NEWKEYS</c>, and changes both keys once the client's has come.</summary>
    internal async Task NewKeysAsync()
    {
        await SendNewKeysAsync();
        await ReadNewKeysAsync();
    }

    internal async Task ReadNewKeysAsync()
    {
        await ReadAsync(MessageType.NewKeys);
#pragma warning disable CA2000 // The reader or the sender owns the cipher.
        _reader.SwitchTo(
            PacketCiphers.Create(Init.CiphersToHost[0], Init.MacsToHost[0], _keys!, toHost: true),
            Strict
        );
#pragma warning restore CA2000
    }

    internal async Task SendNewKeysAsync()
    {
        await SendAsync([MessageType.NewKeys]);
#pragma warning disable CA2000 // The reader or the sender owns the cipher.
        _sender.SwitchTo(
            PacketCiphers.Create(
                Init.CiphersToClient[0],
                Init.MacsToClient[0],
                _keys!,
                toHost: false
            ),
            Strict
        );
#pragma warning restore CA2000
    }

    /// <summary>Accepts the login service.</summary>
    internal async Task AcceptAsync()
    {
        await ReadAsync(MessageType.ServiceRequest);
        await SendAcceptAsync();
    }

    internal Task SendAcceptAsync() =>
        SendAsync([MessageType.ServiceAccept, .. Wired.Strings("ssh-userauth"u8.ToArray())]);

    internal Task SendAsync(byte[] message)
    {
        var writer = _sender.Start();
        writer.Bytes(message);
        return _sender.SendAsync(writer.Length, CancellationToken.None).AsTask().Bounded();
    }

    internal Task SendRawAsync(byte[] bytes) => _stream.WriteAsync(bytes).AsTask().Bounded();

    /// <summary>Its reader, which is the client's, takes any number of messages from here on.</summary>
    internal void LoggedIn() => _reader.LoggedIn = true;

    /// <summary>Reads the client's next message, which must be of a type.</summary>
    internal async Task<byte[]> ReadAsync(byte type)
    {
        var payload = await ReadAnyAsync();
        Assert.Equal(type, payload[0]);
        return payload;
    }

    /// <summary>Reads the client's next message.</summary>
    internal async Task<byte[]> ReadAnyAsync()
    {
        try
        {
            return (await _reader.ReadAsync(CancellationToken.None).AsTask().Bounded()).ToArray();
        }
        catch (TimeoutException e) when (ClientFailure is { } failure)
        {
            throw new TimeoutException($"The client failed before: {failure}", e);
        }
    }

    /// <summary>
    /// The first failure of a client's flow. The test may not have waited for that flow yet, and then
    /// the host's time running out is all it would show.
    /// </summary>
    internal Exception? ClientFailure { get; set; }

    /// <summary>Reads what the client sends until it closes the connection.</summary>
    /// <returns>The types of the messages.</returns>
    internal async Task<List<byte>> ReadToEndAsync()
    {
        var types = new List<byte>();
        while (true)
        {
            try
            {
                types.Add((await ReadAnyAsync())[0]);
            }
            catch (EndOfStreamException)
            {
                return types;
            }
        }
    }

    /// <summary>Takes a new key, as a host does that was set up again.</summary>
    internal void ChangeKey()
    {
        _key.Dispose();
        _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    }

    /// <summary>Asserts that the client has closed the connection and sent nothing more.</summary>
    internal async Task ExpectEndAsync() =>
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            _reader.ReadAsync(CancellationToken.None).AsTask().Bounded()
        );

    /// <summary>The host's side of an attempt that the client ends.</summary>
    internal static async Task EndedAsync(Task playing)
    {
        try
        {
            await playing.Bounded();
        }
        catch (IOException)
        {
            // The client closed the connection.
        }
    }

    /// <summary>Signs another <c>KEXINIT</c> than it sent.</summary>
    internal void ForgetInit() => _hostInit = [.. _hostInit[..^1], 1];

    internal void HangUp() => _stream.Dispose();

    public void Dispose()
    {
        _reader.Dispose();
        _sender.Dispose();
        _shared?.Dispose();
        _key.Dispose();
        _stream.Dispose();
    }
}
