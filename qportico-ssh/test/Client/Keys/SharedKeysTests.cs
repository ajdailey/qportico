using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Which keys the hosts of a way share, and for how long.</summary>
public sealed class SharedKeysTests : IDisposable
{
    private const string _key = "key";
    private const string _other = "other";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_key_lives_until_the_last_host_that_names_its_file_has_let_the_user_in()
    {
        var (first, second, last) = (Host("one", _key), Host("two", _key), Host("three"));
        using var shared = new SharedKeys(Way(first, second, last));
        var key = await KeyAsync();
        var number = NumberOf(key);

        Assert.True(shared.TryKeep(_key, key));
        shared.LoggedIn(first);
        Assert.Same(key, shared.Find(_key));
        Assert.True(KeyFiles.Signs(key));
        shared.LoggedIn(second);

        Assert.Null(shared.Find(_key));
        AssertCleared(number);
        shared.LoggedIn(last);
    }

    [Fact]
    public async Task The_end_of_the_attempt_clears_every_key()
    {
        var shared = new SharedKeys(Way(Host("one", _key, _other), Host("two", _key, _other)));
        var (key, other) = (await KeyAsync(), await KeyAsync());
        var numbers = (byte[][])[NumberOf(key), NumberOf(other)];
        Assert.True(shared.TryKeep(_key, key));
        Assert.True(shared.TryKeep(_other, other));

        shared.Dispose();

        Assert.All(numbers, AssertCleared);
        Assert.Null(shared.Find(_key));
    }

    /// <summary>Each of them would live longer than in a login without a way.</summary>
    [Theory]
    [InlineData("one host")]
    [InlineData("same host twice")]
    [InlineData("last host")]
    [InlineData("other file")]
    [InlineData("second key")]
    public async Task A_key_that_no_other_host_needs_stays_with_its_login(string kind)
    {
        var first = Host("one", kind == "same host twice" ? [_key, _key] : [_key]);
        using var shared = new SharedKeys(
            Way(first, Host("two", kind is "one host" or "same host twice" ? [] : [_key]))
        );
        using var kept = await KeyAsync();
        using var key = await KeyAsync();
        if (kind == "last host")
        {
            shared.LoggedIn(first);
        }
        if (kind == "second key")
        {
            Assert.True(shared.TryKeep(_key, kept));
        }

        Assert.False(shared.TryKeep(kind == "other file" ? _other : _key, key));

        Assert.NotSame(key, shared.Find(_key));
        shared.Dispose();
        Assert.True(KeyFiles.Signs(key));
    }

    [Fact]
    public void The_hosts_behind_are_named_in_the_order_of_the_way()
    {
        var hosts = (SshTarget[])
            [Host("one", _key), Host("two", _other), Host("three", _key), Host("four", _key)];
        using var shared = new SharedKeys(Way(hosts));

        Assert.Equal(["three", "four"], Behind());
        shared.LoggedIn(hosts[0]);
        shared.LoggedIn(hosts[1]);
        Assert.Equal(["four"], Behind());
        shared.LoggedIn(hosts[2]);
        Assert.Empty(Behind());
        Assert.Empty(shared.HostsBehind(_other));

        IEnumerable<string> Behind() => shared.HostsBehind(_key).Select(each => each.Host);
    }

    /// <summary>The same place counts, whatever way it is written. What is no path is nobody's.</summary>
    [Fact]
    public void A_file_is_known_by_its_full_path()
    {
        var path = _folder.File(_key);
        var roundabout = Path.Combine(_folder.File("sub"), "..", _key);
        using var shared = new SharedKeys(
            Way(Host("one", roundabout, "", "\0"), Host("two", path, "", "\0"))
        );

        Assert.Single(shared.HostsBehind(path));
        Assert.Empty(shared.HostsBehind(path + "2"));
        Assert.Empty(shared.HostsBehind(""));
        Assert.Empty(shared.HostsBehind("\0"));
    }

    private static SshTarget Host(string name, params string[] files) =>
        new(name, "someone")
        {
            KnownHosts = [],
            Credentials =
            [
                new SshPasswordCredential(),
                .. files.Select(each => new SshKeyFileCredential(each)),
            ],
        };

    /// <summary>Returns the last host, with the others on the way to it.</summary>
    private static SshTarget Way(params SshTarget[] hosts) =>
        hosts.Aggregate((before, next) => next with { Route = new SshJump(before) });

    private async Task<PrivateKey> KeyAsync()
    {
        var (text, _) = PemFiles.Create("nistP256", "pkcs8");
        using var file = await KeyFiles.ReadTextAsync(_folder, text);
        return KeyFiles.Read(file, "");
    }

    /// <summary>The array itself, which holds zeros once the key was cleared.</summary>
    private static byte[] NumberOf(PrivateKey key)
    {
        var number = Assert.Single(SecretWatch.Held(key, [])).Array;
        Assert.Contains(number, each => each != 0);
        return number;
    }

    private static void AssertCleared(byte[] number) =>
        Assert.All(number, each => Assert.Equal(0, each));
}
