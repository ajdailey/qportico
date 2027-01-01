using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.DevTunnels.Ssh.Events;
using Microsoft.DevTunnels.Ssh.Messages;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// An SSH server in this process, on a free loopback port. It has classical key exchanges only.
/// <see cref="HostProgram"/> lists its commands.
/// </summary>
internal sealed class ManagedHost : IAsyncDisposable
{
    /// <summary>
    /// The most a test lets it send on one channel. After this much read data the client grants more, and the server
    /// library counts wrong when a grant comes while it sends: it then stops for ever, or sends too much.
    /// </summary>
    internal const int MostOutput = 1_000_000;

    private static readonly ClaimsPrincipal _user = new(new ClaimsIdentity("test"));

    private readonly HostBehavior _behavior;
    private readonly SshSessionConfiguration _configuration = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentBag<SshServerSession> _sessions = [];
    private readonly ConcurrentBag<TcpClient> _clients = [];
    private readonly ConcurrentBag<HostTunnels> _tunnels = [];
    private readonly ConcurrentBag<Task<SshServerSession?>> _connecting = [];
    private readonly TraceSource _trace = new("host", SourceLevels.Off);
    private readonly IKeyPair _key;
    private readonly Task _accepting;

    /// <summary>Starts a server.</summary>
    /// <param name="behavior">What it accepts; the password <c>right</c> when null.</param>
    /// <param name="ciphers">Those of the client under test; those of <see cref="Subject.Own"/> when null.</param>
    internal ManagedHost(HostBehavior? behavior = null, IReadOnlyList<string>? ciphers = null)
    {
        _behavior = behavior ?? new HostBehavior { Password = "right" };
        if (_behavior.KeyExchange is { } only)
        {
            _configuration.KeyExchangeAlgorithms.Clear();
            _configuration.KeyExchangeAlgorithms.Add(only);
        }
        if (_behavior.AllAlgorithms)
        {
            Add(_configuration.KeyExchangeAlgorithms, SshAlgorithms.KeyExchange.EcdhNistp521);
            Add(_configuration.PublicKeyAlgorithms, _behavior.KeyType);
        }
        if (_behavior.NewKeysAfter is { } bytes)
        {
            SetKeyRotation(_configuration, bytes);
        }
        _key = _behavior.KeyType.GenerateKeyPair();
        if (_behavior is { KeyExchange: null, AllAlgorithms: false })
        {
            SkipWithoutCommonCipher(ciphers ?? Subject.Own.Ciphers);
        }
        _listener.Start();
        _accepting = AcceptAsync();
    }

    /// <summary>What it offers for the key exchange. On macOS the library has no ECDH.</summary>
    internal IEnumerable<string> KeyExchanges =>
        _configuration
            .KeyExchangeAlgorithms.OfType<KeyExchangeAlgorithm>()
            .Select(each => each.Name);

    internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    internal byte[] PublicKey => _key.GetPublicKeyBytes().ToArray();

    internal string Fingerprint =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(PublicKey)).TrimEnd('=');

    /// <summary>The host's line in a known-hosts file.</summary>
    internal string KnownHostsLine =>
        $"[127.0.0.1]:{Port} {_key.KeyAlgorithmName} {Convert.ToBase64String(PublicKey)}";

    /// <summary>The passwords it received.</summary>
    internal ConcurrentQueue<string> Passwords { get; } = [];

    /// <summary>The answers it received.</summary>
    internal ConcurrentQueue<string> Answers { get; } = [];

    /// <summary>Where clients had it connect to, as they wrote it.</summary>
    internal ConcurrentQueue<string> Targets { get; } = [];

    /// <summary>Whether a client is connected.</summary>
    internal bool HasClients => _sessions.Any(each => !each.IsClosed);

    /// <summary>The programs it ran, in the order they started.</summary>
    internal ConcurrentQueue<HostProgram> Programs { get; } = [];

    /// <summary>
    /// Drops every connection without a goodbye. The library then closes the session by itself. Do not dispose it here:
    /// the client can have gone at the same moment, and the library is not made for two at once.
    /// </summary>
    internal void DropConnections()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        await _accepting.Bounded();
        DropConnections();
        var connected = await Task.WhenAll(_connecting).Bounded();
        await Wait.Until(() => connected.All(session => session?.IsClosed != false));
        foreach (var tunnels in _tunnels)
        {
            await tunnels.DisposeAsync();
        }
        _key.Dispose();
    }

    /// <summary>The library has this setting for tests, but not for those of others.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_KeyRotationThreshold")]
    private static extern void SetKeyRotation(SshSessionConfiguration configuration, int bytes);

    private static void Add<T>(ICollection<T?> list, T algorithm)
        where T : class
    {
        if (!list.Contains(algorithm))
        {
            list.Add(algorithm);
        }
    }

    /// <summary>
    /// Skips the test where no login can work: the server library has AES-GCM only on some
    /// platforms. A test about the key exchange ends before the cipher counts.
    /// </summary>
    private void SkipWithoutCommonCipher(IReadOnlyList<string> ciphers)
    {
        var offered = _configuration
            .EncryptionAlgorithms.Where(each => each is { IsAvailable: true })
            .Select(each => each!.Name)
            .ToList();
        if (!offered.Intersect(ciphers).Any())
        {
            _listener.Dispose();
            _key.Dispose();
            Assert.Skip(
                "The test's server has no cipher of the client on this platform, only "
                    + string.Join(", ", offered)
                    + "."
            );
        }
    }

    private async Task AcceptAsync()
    {
        while (await ClientListener.NextAsync(_listener) is { } client)
        {
            client.NoDelay = true;
            var session = new SshServerSession(_configuration, _trace)
            {
                Credentials = new SshServerCredentials(_key),
            };
            var banners = new Queue<string>(_behavior.Banners);
            session.Authenticating += (_, e) =>
                e.AuthenticationTask = CheckAsync(session, banners, e);
            var tunnels = new HostTunnels(session, _behavior, Targets);
            _tunnels.Add(tunnels);
            session.Request += tunnels.OnRequest;
            session.ChannelOpening += (_, e) =>
            {
                if (e.Channel.ChannelType == SshChannel.SessionChannelType)
                {
                    Programs.Enqueue(new HostProgram(e.Channel, _behavior.RefusePrograms));
                }
                else if (e.IsRemoteRequest)
                {
                    e.OpeningTask = tunnels.ConnectAsync(e);
                }
            };
            _clients.Add(client);
            _sessions.Add(session);
            _connecting.Add(ConnectAsync(session, client));
        }
    }

    /// <returns>The session, or null when no key exchange came about: the library does not close such a session.</returns>
    private static async Task<SshServerSession?> ConnectAsync(
        SshServerSession session,
        TcpClient client
    )
    {
        try
        {
            await session.ConnectAsync(client.GetStream(), CancellationToken.None);
            return session;
        }
        catch (Exception e)
            when (e
                    is SshConnectionException
                        or IOException
                        or ObjectDisposedException
                        or OperationCanceledException
            )
        {
            // The client gave up; a test looks at the client's side.
            client.Dispose();
            return null;
        }
    }

    private async Task<ClaimsPrincipal?> CheckAsync(
        SshServerSession session,
        Queue<string> banners,
        SshAuthenticatingEventArgs e
    )
    {
        while (banners.TryDequeue(out var banner))
        {
            await session.RequestAsync(new BannerMessage(banner), CancellationToken.None);
        }
        var accepted = e.AuthenticationType switch
        {
            SshAuthenticationType.ClientPassword => CheckPassword(e.Password!),
            SshAuthenticationType.ClientPublicKeyQuery or SshAuthenticationType.ClientPublicKey =>
                CheckKey(e.PublicKey!.GetPublicKeyBytes().ToArray()),
            SshAuthenticationType.ClientInteractive => CheckAnswer(e),
            _ => false,
        };
        return accepted ? _user : null;
    }

    private bool CheckPassword(string password)
    {
        Passwords.Enqueue(password);
        return password == _behavior.Password;
    }

    private bool CheckKey(byte[] key) =>
        _behavior.Keys.Any(accepted => accepted.AsSpan().SequenceEqual(key));

    private bool CheckAnswer(SshAuthenticatingEventArgs e)
    {
        if (_behavior.Question is not { } question)
        {
            return false;
        }
        if (e.InfoResponse is { } response)
        {
            var answer = string.Join('|', response.Responses);
            Answers.Enqueue(answer);
            return answer == question.Answer;
        }
        e.InfoRequest = new AuthenticationInfoRequestMessage(question.Title)
        {
            Instruction = question.Instruction,
        };
        e.InfoRequest.AddPrompt(question.Text, !question.Secret);
        return false;
    }
}
