using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>
/// Keys that <c>ssh-add -h</c> limits to a route, used from a real server for a login on a second and a third.
/// </summary>
[Collection(nameof(AgentTests))]
public sealed class AgentRouteTests() : SshContract(Subject.Own)
{
    private readonly Questions _questions = new()
    {
        Passphrases = [OpenSshHost.Passphrase],
        Allow = (_, _) => Task.FromResult(true),
    };

    [Fact]
    public async Task A_limited_key_works_on_its_route_and_nowhere_else()
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        await using var first = await StartAsync("first");
        await using var second = await StartAsync("second");
        await using var other = await StartAsync("other");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        var key = await AddAsync(agent, ["first", "first>second"], first, second, other);
        await using var connection = await ConnectAsync(first);

        // The agent shows it, because there is a way on from here.
        var listed = await connection.RunAsync("ssh-add -L 2>&1");
        var allowed = await connection.RunAsync(Login(second, "echo two"));
        Assert.Single(_questions.AgentUses);
        var refused = await connection.RunAsync($"{Login(other, "echo two")} || echo refused");

        Assert.Contains(key, listed);
        Assert.EndsWith("two\n", allowed, StringComparison.Ordinal);
        Assert.EndsWith("refused\n", refused, StringComparison.Ordinal);
        // The agent has hidden the key from the program, so nobody was asked.
        Assert.Single(_questions.AgentUses);
    }

    /// <summary>
    /// Whoever is root on a host beside the route shows a key that we do not take but that the <c>ssh</c> on the first
    /// host does. We cannot tell the agent of that host then, so its programs must get nothing.
    /// </summary>
    [Theory]
    [InlineData("ssh-ed25519")]
    [InlineData("rsa-sha2-512")]
    public async Task A_host_beside_the_route_cannot_use_a_limited_key(string algorithm)
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        var rsa = Folder.File("short_key");
        await Tool.RunAsync("ssh-keygen", ["-q", "-t", "rsa", "-b", "1024", "-N", "", "-f", rsa]);
        var way = Folder.File("way_key");
        await Tool.GenerateKeyAsync(way, "");
        await using var first = await StartAsync("first");
        await using var second = await StartAsync("second");
        await using var other = await OpenSshHost.StartAsync(
            Folder.File("other"),
            $"HostKey \"{rsa}\""
        );
        await other.AcceptAsync(await File.ReadAllTextAsync($"{way}.pub", CancellationToken.None));
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        var key = await AddAsync(agent, ["first", "first>second"], first, second);
        await using var connection = await ConnectAsync(first);

        var output = await connection.RunAsync(
            Login(
                other,
                $"\"echo there; ssh-add -L 2>&1; {Login(second, "echo two")} || echo refused\"",
                $"-A -i '{way}' -o IdentitiesOnly=yes -o HostKeyAlgorithms={algorithm}"
            )
        );

        Assert.StartsWith("there\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain(key, output);
        Assert.EndsWith("refused\n", output, StringComparison.Ordinal);
        Assert.Empty(_questions.AgentUses);
        // The first host itself still can.
        Assert.EndsWith(
            "two\n",
            await connection.RunAsync(Login(second, "echo two")),
            StringComparison.Ordinal
        );
    }

    /// <summary>The second host passes the agent on, so its programs come through the channel of the first.</summary>
    [Fact]
    public async Task A_route_can_go_on_over_a_second_host()
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        await using var first = await StartAsync("first");
        await using var second = await StartAsync("second");
        await using var third = await StartAsync("third");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await AddAsync(agent, ["first", "first>second", "second>third"], first, second, third);
        await using var connection = await ConnectAsync(first);

        var allowed = await connection.RunAsync(
            Login(second, $"\"{Login(third, "echo three")}\"", "-A")
        );
        // The third is not on the route from the first.
        var refused = await connection.RunAsync($"{Login(third, "echo three")} || echo refused");

        Assert.EndsWith("three\n", allowed, StringComparison.Ordinal);
        Assert.EndsWith("refused\n", refused, StringComparison.Ordinal);
        // For the login on the second, and for the one from there.
        var uses = _questions.AgentUses.ToArray();
        Assert.Equal(2, uses.Length);
        Assert.Empty(uses[0].Behind);
        await CheckBehindAsync(uses[1], "second");
    }

    /// <summary>
    /// Root on the second host tries a login on the third, which refuses it but has signed the connection by then.
    /// With its unsigned last byte changed, the bind of that try calls the third one a host the agent was passed on
    /// to. The question must still name the second, which asks.
    /// </summary>
    [Fact]
    public async Task A_host_behind_cannot_hide_behind_one_it_names_itself()
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        Assert.SkipUnless(Tool.Find("python3") is not null, "There is no python3.");
        await using var first = await StartAsync("first");
        await using var second = await StartAsync("second");
        await using var third = await StartAsync("third");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await AddAsync(agent, [], first, second);
        await using var connection = await ConnectAsync(first);
        var script = Folder.File("mask.py");
        await File.WriteAllTextAsync(script, _mask, CancellationToken.None);

        var output = await connection.RunAsync(
            Login(
                second,
                $"\"python3 -I '{script}' '{Folder.File("relay")}' {Login(third, "true")}\"",
                "-A"
            ) + " 2>&1"
        );

        Assert.Contains("signed", output, StringComparison.Ordinal);
        var use = _questions.AgentUses.Last();
        Assert.IsType<SshUnknownSigning>(use.Purpose);
        await CheckBehindAsync(use, "second", "third");
    }

    /// <summary>The login of older programs: the data to sign does not name the host.</summary>
    [Fact]
    public async Task A_login_without_the_host_in_it_has_the_claimed_one()
    {
        await ForwardingTests.SkipWhereItCannotRunAsync();
        await using var first = await StartAsync("first");
        await using var second = await StartAsync("second");
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await AddAsync(agent, [], first, second);
        await using var connection = await ConnectAsync(first);

        var allowed = await connection.RunAsync(
            Login(second, "echo two", "-o PubkeyAuthentication=unbound")
        );

        Assert.EndsWith("two\n", allowed, StringComparison.Ordinal);
        var login = Assert.IsType<SshLoginSigning>(Assert.Single(_questions.AgentUses).Purpose);
        Assert.Null(login.HostKey);
        Assert.Contains(
            login.ClaimedKey!.Fingerprint,
            await Tool.RunAsync("ssh-keygen", ["-l", "-f", HostKey("second")])
        );
    }

    private const string _mask = """
        import os, socket, struct, subprocess, sys, threading
        up = os.environ["SSH_AUTH_SOCK"]
        path = sys.argv[1]
        binds = []
        listener = socket.socket(socket.AF_UNIX)
        listener.bind(path)
        listener.listen(8)

        def take(s):
            head = b""
            while len(head) < 4:
                part = s.recv(4 - len(head))
                if not part:
                    return None
                head += part
            size = struct.unpack(">I", head)[0]
            body = b""
            while len(body) < size:
                body += s.recv(size - len(body))
            return body

        def put(s, body):
            s.sendall(struct.pack(">I", len(body)) + body)

        def text(value):
            return struct.pack(">I", len(value)) + value

        def ask(s, body):
            put(s, body)
            return take(s)

        def serve(s):
            real = socket.socket(socket.AF_UNIX)
            real.connect(up)
            while (body := take(s)) is not None:
                if body[0] == 27 and body[-1] == 0:
                    binds.append(body[:-1] + b"\x01")
                put(s, ask(real, body))

        def accept():
            while True:
                s, _ = listener.accept()
                threading.Thread(target=serve, args=(s,), daemon=True).start()

        threading.Thread(target=accept, daemon=True).start()
        # ssh connects to a forwarded agent only when a program there uses it.
        command = sys.argv[2:-1] + ["ssh-add -l"]
        subprocess.run(command, env={**os.environ, "SSH_AUTH_SOCK": path}, stdin=subprocess.DEVNULL)
        print("binds", len(binds))
        s = socket.socket(socket.AF_UNIX)
        s.connect(up)
        print("bind", ask(s, binds[0])[0])
        keys = ask(s, b"\x0b")
        size = struct.unpack(">I", keys[5:9])[0]
        blob = keys[9:9 + size]
        answer = ask(s, b"\x0d" + text(blob) + text(b"mock data") + b"\0\0\0\0")
        print("signed" if answer[0] == 14 else "refused")
        """;

    private async Task CheckBehindAsync(SshAgentUse use, params string[] names)
    {
        Assert.Equal(names.Length, use.Behind.Count);
        foreach (var (host, name) in use.Behind.Zip(names))
        {
            Assert.Contains(
                host.Fingerprint,
                await Tool.RunAsync("ssh-keygen", ["-l", "-f", HostKey(name)])
            );
        }
    }

    private Task<OpenSshHost> StartAsync(string name) => OpenSshHost.StartAsync(Folder.File(name));

    private string HostKey(string name) => Path.Combine(Folder.File(name), "host_key.pub");

    /// <summary>Makes a key, which all but the first host accept, and gives it to the agent.</summary>
    /// <returns>The public key in Base64.</returns>
    private async Task<string> AddAsync(TestAgent agent, string[] route, params OpenSshHost[] hosts)
    {
        var key = Folder.File("agent_key");
        await Tool.GenerateKeyAsync(key, "");
        var line = await File.ReadAllTextAsync($"{key}.pub", CancellationToken.None);
        var names = Folder.File("agent_hosts");
        foreach (var name in (string[])["first", "second", "third", "other"])
        {
            if (File.Exists(HostKey(name)))
            {
                await File.AppendAllTextAsync(
                    names,
                    $"{name} {await File.ReadAllTextAsync(HostKey(name), CancellationToken.None)}",
                    CancellationToken.None
                );
            }
        }
        foreach (var host in hosts.Skip(1))
        {
            await host.AcceptAsync(line);
        }
        await agent.RunAsync(
            "ssh-add",
            ["-q", "-H", names, .. route.SelectMany(hop => new[] { "-h", hop }), key]
        );
        return line.Split(' ')[1];
    }

    private async Task<ISshConnection> ConnectAsync(OpenSshHost host) =>
        await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshKeyFileCredential(host.KeyFile)) with
            {
                AgentForwarding = new SshAgentForwarding(),
            },
            _questions,
            CancellationToken.None
        );

    private static string Login(OpenSshHost host, string command, string option = "") =>
        "ssh -F /dev/null -o BatchMode=yes -o IdentityFile=none -o UpdateHostKeys=no "
        + "-o UserKnownHostsFile=/dev/null -o GlobalKnownHostsFile=/dev/null -o LogLevel=ERROR "
        + $"-o StrictHostKeyChecking=no {option} -p {host.Port} {Environment.UserName}@127.0.0.1 "
        + command;
}
