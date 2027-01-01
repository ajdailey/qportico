using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Contract;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Runs alone, because it changes a variable of the process.</summary>
[CollectionDefinition(nameof(AgentTests), DisableParallelization = true)]
public sealed class AgentVariable;

[Collection(nameof(AgentTests))]
public sealed class AgentTests() : AgentContract(Subject.Own);

/// <summary>A login with an SSH agent of the test's own.</summary>
public abstract class AgentContract : SshContract
{
    private protected AgentContract(Subject subject)
        : base(subject) { }

    [Fact]
    public async Task The_agents_key_logs_in()
    {
        OpenSshHost.SkipWhereMissing();
        await using var host = await OpenSshHost.StartAsync(Folder.File("host"));
        var key = Folder.File("agent_key");
        await Tool.GenerateKeyAsync(key, "");
        File.AppendAllText($"{host.KeyFile}.pub", File.ReadAllText($"{key}.pub"));
        await using var agent = await TestAgent.StartAsync(Folder.File("agent"));
        await agent.RunAsync("ssh-add", "-q", key);
        var questions = new Questions();

        await using var connection = await Connector.ConnectAsync(
            host.Target(KnownHosts, new SshAgentCredential()),
            questions,
            CancellationToken.None
        );

        Assert.Empty(questions.Asked);
        Assert.Equal("text\n", await connection.RunAsync("echo text"));
    }
}
