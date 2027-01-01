using System.Text;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A login request as the host reads it.</summary>
internal sealed record LoginRequest(string User, string Method)
{
    /// <summary>Whether a key's request is signed, or a password's has a new one.</summary>
    internal bool Flag { get; init; }

    internal string Algorithm { get; init; } = "";

    internal byte[] Key { get; init; } = [];

    /// <summary>The host's key in it; null when it names none.</summary>
    internal byte[]? HostKey { get; init; }

    internal byte[] Signature { get; init; } = [];

    /// <summary>What the signature is to cover.</summary>
    internal byte[] Signed { get; init; } = [];

    internal string Password { get; init; } = "";

    internal string NewPassword { get; init; } = "";
}

/// <summary>
/// One login against a <see cref="ScriptedHost"/>. The test plays the host after the key exchange, one
/// message for each call.
/// </summary>
internal sealed class LoginScene : IAsyncDisposable, IDialer
{
    internal const string PublicKey = "publickey";
    internal const string Password = "password";

    /// <summary>The form that names the host's key. A request in it counts as <see cref="PublicKey"/>.</summary>
    private const string _hostBound = "publickey-hostbound-v00@openssh.com";

    internal const string Interactive = "keyboard-interactive";

    private readonly TestWorkers _workers;
    private Task<OpenLogin>? _login;
    private SecretWatch? _watch;

    internal LoginScene() => _workers = new TestWorkers(Log);

    private ScriptedHost _host = new();

    /// <summary>The host the test plays; the second one after <see cref="Continue"/>.</summary>
    internal ScriptedHost Host
    {
        get => _host;
        init => (_host, _first) = (value, value);
    }

    private ScriptedHost? _first;

    /// <summary>What the client reaches when it connects once more; null when it must not.</summary>
    internal ScriptedHost? Second { get; init; }

    /// <summary>Called when the client connects, with the number of the connection.</summary>
    internal Action<int> Dialing { get; init; } = _ => { };

    /// <summary>Plays the second host from here on.</summary>
    internal void Continue()
    {
        (_first, _host) = (_host, Second!);
    }

    internal TestLog Log { get; } = new();

    internal TimeProvider Time { get; init; } = TimeProvider.System;

    internal TimeSpan Timeout { get; init; } = TestSettings.Bound;

    internal Questions Questions { get; init; } =
        new() { Trust = (_, _) => ValueTask.FromResult(SshTrust.Once) };

    internal SshCredential[] Credentials { get; init; } = [];

    internal bool AllowWeak { get; init; }

    internal SshRoute? Route { get; init; }

    /// <summary>Puts something, such as a proxy, between the client and the host.</summary>
    internal Func<Stream, Stream> Between { get; init; } = stream => stream;

    internal KeyExchangeProtection Required { get; init; } = KeyExchangeProtection.Classical;

    /// <summary>How often the client has connected.</summary>
    internal int Dials { get; private set; }

    internal IAgentEndpoint? Agent
    {
        init => Agents = value is null ? [] : [value];
    }

    internal IReadOnlyList<IAgentEndpoint> Agents { get; init; } = [];

    /// <summary>Has no ticket unless the test gives it one: it must never use the user's.</summary>
    internal IKerberos Kerberos { get; init; } =
        new ScriptedKerberos(() => throw new IOException("There is no ticket."));

    /// <summary>The host as the user names it.</summary>
    internal string Name { get; init; } = "mock.example";

    internal CancellationToken Cancel { get; init; } = CancellationToken.None;

    /// <summary>The signature algorithms the host names; null when it names none.</summary>
    internal string? SignatureAlgorithms { get; init; }

    /// <summary>The version of the login that names the host's key; null when the host has none.</summary>
    internal string? HostBound { get; init; }

    internal string[] KnownHosts { get; init; } = [];

    /// <summary>Changes the target before the login.</summary>
    internal Func<SshTarget, SshTarget> Change { get; init; } = target => target;

    /// <summary>The target of the login, after <see cref="Change"/>.</summary>
    internal SshTarget? Target { get; private set; }

    /// <summary>The address the client last looked for an agent at.</summary>
    internal string? AgentAddress { get; private set; }

    internal Task<OpenLogin> Login => _login!;

    /// <summary>Runs the tasks of the client.</summary>
    internal TestWorkers Workers => _workers;

    /// <summary>Starts the login; the host has done nothing yet.</summary>
    internal void Begin()
    {
        var target = new SshTarget(Name, "someone")
        {
            Credentials = Credentials,
            KnownHosts = KnownHosts,
            Timeout = Timeout,
            AllowWeak = AllowWeak,
            Required = Required,
            Route = Route,
        };
        var parts = new LoginParts(_workers.Workers, Log)
        {
            Dialer = this,
            Time = Time,
            FindAgents = address =>
            {
                AgentAddress = address;
                return Agents;
            },
            Kerberos = Kerberos,
        };
        _watch?.Start();
        Target = Change(target);
        _login = NoteAsync(new LoginAttempt(Target, Questions, parts).RunAsync(Cancel));
        SecretWatch.Stop();
    }

    /// <summary>Watches the secrets of the login, and not those of the host. The caller disposes it.</summary>
    internal SecretWatch Watch()
    {
        _watch = new SecretWatch();
        SecretWatch.Stop();
        return _watch;
    }

    /// <summary>
    /// Plays the host up to the request that asks for its methods, and names them. Without a name that
    /// request is left unanswered.
    /// </summary>
    internal async Task StartAsync(params string[] methods)
    {
        Begin();
        await GoOnAsync(methods);
    }

    /// <summary>The same for a login that has begun.</summary>
    internal async Task GoOnAsync(params string[] methods)
    {
        await Host.StartAsync();
        await Host.ReplyAsync();
        await Host.NewKeysAsync();
        if (SignatureAlgorithms is not null)
        {
            await Host.SendAsync(Extensions(SignatureAlgorithms));
        }
        if (HostBound is not null)
        {
            await Host.SendAsync(Extensions(HostBound, "publickey-hostbound@openssh.com"));
        }
        await Host.AcceptAsync();
        var request = await ReadAsync();
        Assert.Equal(("someone", "none"), (request.User, request.Method));
        if (methods.Length > 0)
        {
            await RefuseAsync(methods);
        }
    }

    internal static byte[] Extensions(string value, string name = "server-sig-algs") =>
        [
            MessageType.ExtensionInfo,
            0,
            0,
            0,
            1,
            .. Wired.Strings(Encoding.ASCII.GetBytes(name), Encoding.ASCII.GetBytes(value)),
        ];

    internal Task RefuseAsync(params string[] methods) =>
        Host.SendAsync(Failure(partial: false, methods));

    /// <summary>Takes a step of the login and asks for more.</summary>
    internal Task AcceptPartAsync(params string[] methods) =>
        Host.SendAsync(Failure(partial: true, methods));

    private static byte[] Failure(bool partial, string[] methods) =>
        [
            MessageType.LoginFailure,
            .. Wired.Strings(Encoding.ASCII.GetBytes(string.Join(',', methods))),
            partial ? (byte)1 : (byte)0,
        ];

    internal static byte[] Banner(string text) =>
        [MessageType.Banner, .. Wired.Strings(Encoding.UTF8.GetBytes(text), [])];

    internal static byte[] Ask(string title, string instruction, params string[] questions) =>
        Wired.Bytes(
            (ref writer) =>
            {
                writer.Byte(MessageType.QuestionRequest);
                writer.Text(title);
                writer.Text(instruction);
                writer.Text("");
                writer.UInt32((uint)questions.Length);
                foreach (var question in questions)
                {
                    writer.Text(question);
                    writer.Boolean(false);
                }
            }
        );

    /// <summary>Says that the host would take a key.</summary>
    internal Task AcceptKeyAsync(LoginRequest request) =>
        AcceptKeyAsync(request.Algorithm, request.Key);

    internal Task AcceptKeyAsync(string algorithm, byte[] key) =>
        Host.SendAsync([
            MessageType.PublicKeyOk,
            .. Wired.Strings(Encoding.ASCII.GetBytes(algorithm), key),
        ]);

    /// <summary>Lets the client in, and waits for it.</summary>
    internal async Task<OpenLogin> SucceedAsync()
    {
        await Host.SendAsync([MessageType.LoginSuccess]);
        return await Login.Bounded();
    }

    /// <summary>Waits for the failure of the login, and that nothing more was sent.</summary>
    internal async Task<SshException> FailAsync(SshFailure failure)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => Login.Bounded());
        Assert.True(e.Failure == failure, e.ToString());
        Assert.Empty(await Host.ReadToEndAsync());
        return e;
    }

    /// <summary>Reads the client's next login request.</summary>
    internal async Task<LoginRequest> ReadAsync() =>
        Parse(await Host.ReadAsync(MessageType.LoginRequest));

    /// <summary>Reads the next request, which asks about a key and has no signature.</summary>
    internal async Task<LoginRequest> ReadQueryAsync()
    {
        var request = await ReadAsync();
        Assert.Equal((PublicKey, false), (request.Method, request.Flag));
        return request;
    }

    /// <summary>Reads the next request, which must have the right signature of its key.</summary>
    internal async Task<LoginRequest> ReadSignedAsync(bool allowSha1 = false)
    {
        var request = await ReadAsync();
        Assert.Equal((PublicKey, true), (request.Method, request.Flag));
        var isCertificate = Certificate.IsName(request.Algorithm);
        Signatures.Verify(
            isCertificate
                ? Certificate.Parse(request.Key).Key!
                : QPortico.Ssh.Client.Crypto.PublicKey.Parse(request.Key),
            Certificate.PlainName(request.Algorithm),
            request.Signed,
            request.Signature,
            allowSha1
        );
        return request;
    }

    /// <summary>Reads the answers to a question.</summary>
    internal async Task<string[]> ReadAnswersAsync()
    {
        var payload = await Host.ReadAsync(MessageType.QuestionResponse);
        var reader = new WireReader(payload.AsSpan(1));
        var answers = new string[reader.ReadUInt32()];
        for (var i = 0; i < answers.Length; i++)
        {
            answers[i] = Encoding.UTF8.GetString(reader.ReadString());
        }
        reader.End();
        return answers;
    }

    private LoginRequest Parse(byte[] payload)
    {
        var reader = new WireReader(payload.AsSpan(1));
        var user = Encoding.UTF8.GetString(reader.ReadString());
        Assert.Equal("ssh-connection", reader.ReadName());
        var request = new LoginRequest(user, reader.ReadName());
        switch (request.Method)
        {
            case Password:
                request = request with
                {
                    Flag = reader.ReadBoolean(),
                    Password = Encoding.UTF8.GetString(reader.ReadString()),
                };
                if (request.Flag)
                {
                    request = request with
                    {
                        NewPassword = Encoding.UTF8.GetString(reader.ReadString()),
                    };
                }
                break;
            case PublicKey or _hostBound:
                var isBound = request.Method == _hostBound;
                request = request with
                {
                    Method = PublicKey,
                    Flag = reader.ReadBoolean(),
                    Algorithm = reader.ReadName(),
                    Key = reader.ReadString().ToArray(),
                    HostKey = isBound ? reader.ReadString().ToArray() : null,
                };
                if (request.Flag)
                {
                    var end = payload.Length - reader.Remaining;
                    request = request with
                    {
                        Signature = reader.ReadString().ToArray(),
                        Signed = [.. Wired.Strings(Host.SessionId), .. payload.AsSpan(0, end)],
                    };
                }
                break;
            case LoginRequests.Kerberos:
                Assert.Equal(1u, reader.ReadUInt32());
                Assert.Equal(LoginRequests.KerberosMechanism, reader.ReadString());
                break;
            case Interactive:
                reader.ReadString();
                reader.ReadString();
                break;
        }
        reader.End();
        return request;
    }

    Task<Dialed> IDialer.DialAsync(string host, int port, TimeSpan left, CancellationToken cancel)
    {
        Dials++;
        Dialing(Dials);
        var reached = Dials == 1 ? _first ?? _host : Second;
        Assert.NotNull(reached);
        return Task.FromResult(new Dialed(Between(reached.Near), "mock", null));
    }

    /// <summary>Keeps the client's failure for a host that waits in vain.</summary>
    private async Task<OpenLogin> NoteAsync(Task<OpenLogin> login)
    {
        try
        {
            return await login;
        }
        catch (Exception e)
        {
            Host.ClientFailure ??= e;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Host.HangUp();
        Second?.HangUp();
        if (_login is { } login)
        {
            await login.Bounded().ContinueWith(_ => { }, TaskScheduler.Default);
            if (login.IsCompletedSuccessfully)
            {
                var open = await login;
                open.Dispose();
                if (open.Way is { } way)
                {
                    await way.DisposeAsync();
                }
            }
        }
        await _workers.DisposeAsync();
        _first?.Dispose();
        _host.Dispose();
        Second?.Dispose();
    }
}
