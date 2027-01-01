using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>
/// The ways to log in: the agent when there is one, the key files, the host's own questions, then the password. The
/// configuration files can order and remove them; a name there that we do not use adds nothing.
/// </summary>
/// <param name="services">The environment.</param>
/// <param name="os">The operating system's values.</param>
/// <param name="paths">Checks the paths.</param>
internal sealed class LoginWays(SessionServices services, OsTraits os, ConfigPaths paths)
{
    /// <summary>Returns them in their order.</summary>
    internal List<SshCredential> For(HostConfig config)
    {
        string[] order = ["publickey", "keyboard-interactive", "password"];
        List<SshCredential> credentials = [];
        foreach (var name in (config.PreferredAuthentications ?? order).Distinct())
        {
            switch (name)
            {
                case "publickey" when config.KeyLogin ?? true:
                    AddKeys(config, credentials);
                    break;
                case "keyboard-interactive" when config.InteractiveLogin ?? true:
                    credentials.Add(new SshInteractiveCredential());
                    break;
                case "password" when config.PasswordLogin ?? true:
                    credentials.Add(new SshPasswordCredential());
                    break;
            }
        }
        return credentials;
    }

    private void AddKeys(HostConfig config, List<SshCredential> credentials)
    {
        // The files OpenSSH looks for, in the order QPortico tries them.
        var files = config.IdentityFiles is { } named
            ? paths.Usable(named)
            : [.. paths.Keys.Where(File.Exists)];
        if (Agent(config) is { } agent)
        {
            credentials.Add(config.IdentitiesOnly ?? false ? agent with { Only = files } : agent);
        }
        credentials.AddRange(files.Select(path => new SshKeyFileCredential(path)));
    }

    /// <summary>
    /// Returns the agent to ask; null for none. When the files name one that cannot be used, no other is asked: it
    /// could offer keys that the user keeps from this host.
    /// </summary>
    private SshAgentCredential? Agent(HostConfig config)
    {
        if (config.IdentityAgent is not { } agent)
        {
            return os.HasSshAgent(name => services.Environment.GetValueOrDefault(name))
                ? new SshAgentCredential()
                : null;
        }
        if (agent.Value.Length == 0)
        {
            return null;
        }
        // The client checks the name of a pipe.
        return agent.Value.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
                ? new SshAgentCredential { Address = agent.Value }
            : paths.Usable([agent]) is [var path] ? new SshAgentCredential { Address = path }
            : null;
    }
}
