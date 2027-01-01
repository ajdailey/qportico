using System.Runtime.CompilerServices;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// Keeps the tests away from the user's SSH agent. On Windows an unset variable would lead to the
/// system's agent, so it names an agent that does not exist.
/// </summary>
internal static class NoAgent
{
    internal const string Variable = "SSH_AUTH_SOCK";

    [ModuleInitializer]
    internal static void Set() =>
        Environment.SetEnvironmentVariable(
            Variable,
            Path.Combine(AppContext.BaseDirectory, "no-agent")
        );
}
