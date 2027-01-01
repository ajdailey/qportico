using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// A proxy on a free loopback port. It connects every request to one port of this computer, whatever host it
/// names, and shares no code with the client.
/// </summary>
internal sealed class TestProxy : IAsyncDisposable
{
    private const string _nonce = "mock-nonce";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly SshProxyKind _kind;
    private readonly int _target;
    private readonly string? _login;
    private readonly string? _digest;
    private readonly MockTlsCertificate? _certificate;
    private readonly Task _running;

    /// <param name="kind">What it speaks.</param>
    /// <param name="target">The port it connects to.</param>
    /// <param name="login">The name and password it wants, with a colon between them; null for none.</param>
    /// <param name="digest">The algorithm of an HTTP proxy that wants a digest; null for the password itself.</param>
    /// <param name="certificate">What an HTTPS proxy shows.</param>
    internal TestProxy(
        SshProxyKind kind,
        int target,
        string? login = null,
        string? digest = null,
        MockTlsCertificate? certificate = null
    )
    {
        (_kind, _target, _login, _digest, _certificate) = (
            kind,
            target,
            login,
            digest,
            certificate
        );
        _listener.Start();
        _running = RunAsync();
    }

    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The hosts it was asked for, with their ports.</summary>
    internal ConcurrentQueue<string> Hosts { get; } = [];

    /// <summary>The logins it was given.</summary>
    internal ConcurrentQueue<string> Logins { get; } = [];

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running.Bounded();
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task RunAsync()
    {
        var carried = new List<Task>();
        try
        {
            while (await ClientListener.NextAsync(_listener, _stop.Token) is { } client)
            {
                carried.Add(CarryAsync(client));
            }
        }
        catch (OperationCanceledException)
        {
            // The end of the test.
        }
        await Task.WhenAll(carried);
    }

    private async Task CarryAsync(TcpClient client)
    {
        using var near = client;
        using var far = new TcpClient();
        try
        {
            await using var secure = _certificate is null
                ? null
                : new MockTlsServer(near.GetStream(), _certificate);
            if (secure is not null)
            {
                await secure.HandshakeAsync(_stop.Token);
            }
            Stream stream = secure ?? (Stream)near.GetStream();
            var isTaken = _kind switch
            {
                SshProxyKind.Http or SshProxyKind.Https => await TakeHttpAsync(stream),
                SshProxyKind.Socks5 => await TakeSocks5Async(stream),
                _ => await TakeSocks4Async(stream),
            };
            if (!isTaken)
            {
                return;
            }
            await far.ConnectAsync(IPAddress.Loopback, _target, _stop.Token);
            byte[] answer = _kind switch
            {
                SshProxyKind.Http or SshProxyKind.Https =>
                    "HTTP/1.1 200 Connected\r\nVia: mock\r\n\r\n"u8.ToArray(),
                SshProxyKind.Socks5 => [5, 0, 0, 1, 127, 0, 0, 1, 0, 0],
                _ => [0, 90, 0, 0, 0, 0, 0, 0],
            };
            await stream.WriteAsync(answer, _stop.Token);
            // The end of one direction ends both.
            await Task.WhenAny(
                CopyAsync(stream, far.GetStream()),
                CopyAsync(far.GetStream(), stream)
            );
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // The client or the test has ended.
        }
    }

    private async Task CopyAsync(Stream from, Stream to)
    {
        try
        {
            await from.CopyToAsync(to, _stop.Token);
        }
        catch (Exception e)
            when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The other direction, the client or the test has ended.
        }
    }

    private async Task<bool> TakeHttpAsync(Stream stream)
    {
        var request = (await ReadUntilAsync(stream, "\r\n\r\n")).Split("\r\n");
        var login = request
            .Where(line => line.StartsWith("Proxy-Authorization: Basic ", StringComparison.Ordinal))
            .Select(line => Encoding.UTF8.GetString(Convert.FromBase64String(line.Split(' ')[2])))
            .SingleOrDefault();
        if (!(_digest is null ? Accepts(login) : AcceptsDigest(request)))
        {
            var wanted = _digest is null
                ? "Basic realm=\"mock\""
                : $"Digest realm=\"mock\", nonce=\"{_nonce}\", qop=\"auth\", algorithm={_digest}";
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 407 Login\r\nProxy-Authenticate: {wanted}\r\n\r\n"
                ),
                _stop.Token
            );
            return false;
        }
        Hosts.Enqueue(request[0].Split(' ')[1]);
        return true;
    }

    /// <summary>Checks a digest as RFC 7616 Sec 3.4.1 describes it.</summary>
    private bool AcceptsDigest(string[] request)
    {
        const string start = "Proxy-Authorization: Digest ";
        var line = request.SingleOrDefault(each =>
            each.StartsWith(start, StringComparison.Ordinal)
        );
        if (line is null)
        {
            return false;
        }
        Logins.Enqueue(line[start.Length..]);
        var values = line[start.Length..]
            .Split(", ")
            .Select(each => each.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1].Trim('"'));
        var login = _login!.Split(':');
        var key = Hash($"{login[0]}:mock:{login[1]}");
        if (_digest!.EndsWith("-sess", StringComparison.Ordinal))
        {
            key = Hash($"{key}:{_nonce}:{values["cnonce"]}");
        }
        var target = Hash($"CONNECT:{request[0].Split(' ')[1]}");
        return values["username"] == login[0]
            && values["response"]
                == Hash($"{key}:{_nonce}:{values["nc"]}:{values["cnonce"]}:auth:{target}");
    }

    private string Hash(string text) =>
        Convert.ToHexStringLower(
#pragma warning disable CA5351 // A proxy can want it.
            _digest!.StartsWith("MD5", StringComparison.Ordinal)
                ? MD5.HashData(Encoding.UTF8.GetBytes(text))
                : SHA256.HashData(Encoding.UTF8.GetBytes(text))
#pragma warning restore CA5351
        );

    private async Task<bool> TakeSocks5Async(Stream stream)
    {
        var methods = await ReadAsync(stream, (await ReadAsync(stream, 2))[1]);
        if (_login is not null)
        {
            if (!methods.Contains((byte)2))
            {
                await stream.WriteAsync(new byte[] { 5, 0xFF }, _stop.Token);
                return false;
            }
            await stream.WriteAsync(new byte[] { 5, 2 }, _stop.Token);
            await ReadAsync(stream, 1);
            var login = $"{await ReadTextAsync(stream)}:{await ReadTextAsync(stream)}";
            var isRight = Accepts(login);
            await stream.WriteAsync(new byte[] { 1, isRight ? (byte)0 : (byte)1 }, _stop.Token);
            if (!isRight)
            {
                return false;
            }
        }
        else
        {
            await stream.WriteAsync(new byte[] { 5, 0 }, _stop.Token);
        }
        var host = (await ReadAsync(stream, 4))[3] switch
        {
            1 => new IPAddress(await ReadAsync(stream, 4)).ToString(),
            4 => new IPAddress(await ReadAsync(stream, 16)).ToString(),
            _ => await ReadTextAsync(stream),
        };
        var port = await ReadAsync(stream, 2);
        Hosts.Enqueue($"{host}:{(port[0] << 8) + port[1]}");
        return true;
    }

    private async Task<bool> TakeSocks4Async(Stream stream)
    {
        var start = await ReadAsync(stream, 8);
        Logins.Enqueue(await ReadUntilAsync(stream, "\0"));
        var host = start is [_, _, _, _, 0, 0, 0, not 0]
            ? await ReadUntilAsync(stream, "\0")
            : new IPAddress(start[4..]).ToString();
        Hosts.Enqueue($"{host}:{(start[2] << 8) + start[3]}");
        return true;
    }

    private bool Accepts(string? login)
    {
        if (login is not null)
        {
            Logins.Enqueue(login);
        }
        return _login is null || login == _login;
    }

    private async Task<byte[]> ReadAsync(Stream stream, int count)
    {
        var bytes = new byte[count];
        await stream.ReadExactlyAsync(bytes, _stop.Token);
        return bytes;
    }

    private async Task<string> ReadTextAsync(Stream stream) =>
        Encoding.UTF8.GetString(await ReadAsync(stream, (await ReadAsync(stream, 1))[0]));

    private async Task<string> ReadUntilAsync(Stream stream, string end)
    {
        var text = new StringBuilder();
        while (!text.ToString().EndsWith(end, StringComparison.Ordinal))
        {
            text.Append((char)(await ReadAsync(stream, 1))[0]);
        }
        return text.ToString()[..^end.Length];
    }
}
