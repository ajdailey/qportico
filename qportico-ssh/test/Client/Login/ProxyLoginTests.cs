using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Channels;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Whole logins through a proxy.</summary>
public sealed class ProxyLoginTests : IAsyncDisposable, IClassFixture<KeyFileCheck>
{
    /// <summary>No resolver knows it (RFC 6761), so a login shows that nobody here looked it up.</summary>
    private const string _name = "mock-host.invalid";

    private readonly TemporaryFolder _folder = new();
    private readonly TestWorkers _workers = new(new TestLog());

    private readonly MockAuthority _certificates = new();

    private string KnownHosts => _folder.File("known_hosts");

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
        await _certificates.DisposeAsync();
    }

    [Theory]
    [InlineData(SshProxyKind.Http, true)]
    [InlineData(SshProxyKind.Http, false)]
    [InlineData(SshProxyKind.Https, true)]
    [InlineData(SshProxyKind.Https, false)]
    [InlineData(SshProxyKind.Socks5, true)]
    [InlineData(SshProxyKind.Socks5, false)]
    [InlineData(SshProxyKind.Socks4a, false)]
    [InlineData(SshProxyKind.Http, true, "SHA-256")]
    [InlineData(SshProxyKind.Http, true, "MD5-sess")]
    [InlineData(SshProxyKind.Https, true, "SHA-256-sess")]
    public async Task A_login_works_through_a_proxy(
        SshProxyKind kind,
        bool wantsLogin,
        string? digest = null
    )
    {
        await using var host = new ManagedHost(ciphers: new Offers().Ciphers);
        await using var proxy = new TestProxy(
            kind,
            host.Port,
            wantsLogin ? "me:mock-proxy" : null,
            digest,
            kind == SshProxyKind.Https ? _certificates.Issue("127.0.0.1") : null
        );
        var questions = new Questions
        {
            Passwords = ["right"],
            ProxyPasswords = ["mock-wrong", "mock-proxy"],
        };
        var address = new SshProxy(kind, "127.0.0.1", proxy.Port, "me");
        var target = new SshTarget(_name, "someone", 2_022)
        {
            Credentials = [new SshPasswordCredential()],
            KnownHosts = [KnownHosts],
            Timeout = TestSettings.Bound,
            Route = address,
        };

        await using (
            var connection = await new SshConnector(new TestLog(), _workers.Workers)
            {
                Tls = _certificates.Client,
            }
                .ConnectAsync(target, questions, CancellationToken.None)
                .Bounded()
        )
        {
            Assert.Equal(host.Fingerprint, connection.Protection.HostKey.Fingerprint);
        }

        Assert.Equal([$"{_name}:2022"], proxy.Hosts);
        // The key belongs to the host, and the proxy's password never goes to it.
        Assert.StartsWith(
            $"[{_name}]:2022 ",
            await File.ReadAllTextAsync(KnownHosts, CancellationToken.None),
            StringComparison.Ordinal
        );
        Assert.Equal(["right"], host.Passwords);
        var login = digest is null ? "password" : "Digest";
        string[] asked = wantsLogin
            ? [$"proxy {login} 1 {address}", $"proxy {login} 2 {address}"]
            : [];
        Assert.Equal([.. asked, $"trust {host.Fingerprint}", "password 1"], questions.Asked);
        Assert.All(questions.Texts.SelectMany(text => text), c => Assert.Equal('\0', c));
    }

    /// <summary>The login goes on, but the proxy's password is not needed any more.</summary>
    [Fact]
    public async Task The_password_is_cleared_once_the_host_is_trusted()
    {
        await using var scene = Scene("HTTP/1.1 407 \r\nProxy-Authenticate: Basic\r\n\r\n");

        await scene.StartAsync();

        Assert.All(scene.Questions.Texts.Single(), c => Assert.Equal('\0', c));
        await scene.RefuseAsync(LoginScene.Password);
        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task A_silent_proxy_takes_the_whole_time()
    {
        var time = new ManualTime();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scene = new LoginScene
        {
            Route = new SshProxy(SshProxyKind.Http, "mock-proxy", 1),
            Between = stream => new ProxiedStream(stream, null, asked.SetResult),
            Time = time,
            Timeout = TimeSpan.FromSeconds(10),
        };
        scene.Begin();
        await asked.Task.Bounded();

        time.Advance(TimeSpan.FromSeconds(10));

        var e = await scene.FailAsync(SshFailure.TimedOut);
        Assert.Equal(TimeSpan.FromSeconds(10), e.Limit);
        Assert.Equal("mock-proxy", e.Proxy?.Host);
    }

    private static LoginScene Scene(string first)
    {
        var dials = 0;
        var host = new ScriptedHost();
        return new LoginScene
        {
            Host = host,
            Second = host,
            Route = new SshProxy(SshProxyKind.Http, "mock-proxy", 1, "me"),
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                ProxyPasswords = ["mock-proxy"],
            },
            Between = stream =>
                dials++ == 0
                    ? new ProxiedStream(new MemoryStream(), first)
                    : new ProxiedStream(stream, "HTTP/1.1 200 \r\n\r\n"),
        };
    }
}

/// <summary>Takes the first write as a request to a proxy, and answers it in front of the host.</summary>
/// <param name="inner">The connection to the host.</param>
/// <param name="answer">The answer; null for none.</param>
/// <param name="asked">Called with the request.</param>
internal sealed class ProxiedStream(Stream inner, string? answer, Action? asked = null)
    : WrappedStream(inner)
{
    private readonly TaskCompletionSource<int> _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly Queue<byte> _answer = new(Encoding.ASCII.GetBytes(answer ?? ""));
    private bool _isAsked;

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        if (_isAsked)
        {
            return base.WriteAsync(buffer, cancellationToken);
        }
        _isAsked = true;
        asked?.Invoke();
        return ValueTask.CompletedTask;
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        if (answer is null)
        {
            return new ValueTask<int>(_closed.Task);
        }
        if (!_answer.TryDequeue(out var next))
        {
            return base.ReadAsync(buffer, cancellationToken);
        }
        buffer.Span[0] = next;
        return ValueTask.FromResult(1);
    }

    protected override void Dispose(bool disposing)
    {
        _closed.TrySetResult(0);
        base.Dispose(disposing);
    }
}
