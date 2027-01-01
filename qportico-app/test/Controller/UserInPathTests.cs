using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>A path that <c>%r</c> gave the user name of the host shows <c>%r</c> in the log.</summary>
public sealed class UserInPathTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public static TheoryData<string> Users =>
        OsTraits.Current.IsFileName("me:flagword") ? ["ann", "me:flagword"] : ["ann"];

    public void Dispose() => _scene.Dispose();

    /// <summary>The window names the file as it is.</summary>
    [Theory]
    [MemberData(nameof(Users))]
    public void A_failed_login(string user)
    {
        _scene.Services.Config.User("UserKnownHostsFile ~/.ssh/%r_hosts");
        _scene.Services.Ssh.Login = (_, _) =>
        {
            var path = _scene.Services.Ssh.Target!.KnownHosts[0];
            throw new SshException(SshFailure.KnownHostsUnreadable, $"The file {path} is bad")
            {
                FilePath = path,
            };
        };
        _scene.Open($"{user}@x");

        Check($"{Path.DirectorySeparatorChar}%r_hosts is bad", user);
        _scene.Until(() => _scene.Text.Contains($"{user}_hosts", StringComparison.Ordinal));
    }

    /// <summary>The log has the whole text of such an exception, with the one behind it.</summary>
    [Theory]
    [MemberData(nameof(Users))]
    public void A_failure_that_nobody_expected(string user)
    {
        _scene.Services.Config.User("RevokedHostKeys ~/.ssh/%r/revoked");
        _scene.Services.Ssh.Login = (_, _) =>
            throw new InvalidOperationException(
                "mock reason",
                new IOException($"Denied: '{_scene.Services.Ssh.Target!.RevokedKeys}'")
            );
        _scene.Open($"{user}@x");

        Check($"%r{Path.DirectorySeparatorChar}revoked'", user);
    }

    [Theory]
    [MemberData(nameof(Users))]
    public void An_included_file(string user)
    {
        _scene.Services.Config.User("Include more_%r");
        _scene.Services.Config.Set(
            Path.Combine(_scene.Services.Home, ".ssh", $"more_{user}"),
            "Mock yes",
            "Port none"
        );
        _scene.Open($"{user}@x");

        Check("more_%r, line 2: ", user);
    }

    [Theory]
    [MemberData(nameof(Users))]
    public void A_line_of_an_included_file_without_an_effect(string user)
    {
        _scene.Services.Config.User("Include more_%r");
        _scene.Services.Config.Set(
            Path.Combine(_scene.Services.Home, ".ssh", $"more_{user}"),
            "Mock yes"
        );
        _scene.Open($"{user}@x");

        Check("more_%r, line 1: Mock has no effect", user);
    }

    /// <summary>A jump host has its own user.</summary>
    [Theory]
    [MemberData(nameof(Users))]
    public void A_file_of_a_jump_host(string user)
    {
        _scene.Services.Config.User(
            "Host x",
            $"ProxyJump {user}@y",
            "Host y",
            "UserKnownHostsFile ~/.ssh/%r_hosts"
        );
        _scene.Services.Ssh.Login = (_, _) =>
        {
            var jump = ((SshJump)_scene.Services.Ssh.Target!.Route!).Host;
            throw new SshException(SshFailure.Other, $"{jump.KnownHosts[0]} is bad").At(jump);
        };
        _scene.Open("bob@x");

        Check("%r_hosts is bad", user);
    }

    /// <summary>Waits for a line, and checks all of them.</summary>
    private void Check(string expected, string user)
    {
        var log = _scene.Services.App.Recent;
        _scene.Until(() =>
            log.Snapshot().Any(line => line.Contains(expected, StringComparison.Ordinal))
        );
        Assert.DoesNotContain(log.Snapshot(), line =>
            line.Contains(user, StringComparison.Ordinal)
        );
    }
}
