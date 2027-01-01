using QPortico.App.Connection;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Connection;

public sealed class LocalComputerTests
{
    /// <summary>Windows ignores the case of a name, so <c>${path}</c> finds <c>PATH</c> there only.</summary>
    [Fact]
    public void The_environment_compares_names_as_the_system_does()
    {
        var name = Environment.GetEnvironmentVariables().Keys.Cast<string>().First();
        var value = Environment.GetEnvironmentVariable(name);

        Assert.Equal(value, LocalComputer.Environment(new LinuxTraits())[name]);
        Assert.Equal(
            value,
            LocalComputer.Environment(new WindowsTraits())[name.ToLowerInvariant()]
        );
    }

    [Fact]
    public void The_systems_addresses_can_be_asked_for() =>
        Assert.NotNull(LocalComputer.Addresses());
}
