using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Tests.Hosts;

/// <summary>Each setting with each choice of the sources that state it.</summary>
public sealed class HostResolverTests
{
    private static readonly ConfigSource _line = new("config", 15, false);

    private static readonly OriginKind[] _kinds = Enum.GetValues<OriginKind>();

    [Fact]
    public void The_first_source_that_states_a_setting_gives_it()
    {
        for (var stated = 0; stated < 16; stated++)
        {
            bool States(OriginKind kind) => (stated & (1 << (int)kind)) != 0;
            string? User(OriginKind kind) => States(kind) ? $"user{kind}" : null;
            int? Port(OriginKind kind) => States(kind) ? 1000 + (int)kind : null;
            var resolver = new HostResolver(
                new Destination("h", User(OriginKind.Typed), Port(OriginKind.Typed)),
                new HostSettings(User(OriginKind.Host), Port(OriginKind.Host)),
                new HostGroup("g", "Group")
                {
                    Settings = new HostSettings(User(OriginKind.Group), Port(OriginKind.Group)),
                }
            );
            var config = new HostConfig("h")
            {
                User = User(OriginKind.Config),
                UserSource = _line,
                Port = Port(OriginKind.Config),
                PortSource = _line,
            };
            var first = _kinds.First(kind => kind == OriginKind.Default || States(kind));
            var origin = new Origin(
                first,
                first == OriginKind.Group ? "Group" : null,
                first == OriginKind.Config ? _line : null
            );

            Assert.Equal(new(User(first) ?? "local", origin), resolver.User(config, "local"));
            Assert.Equal(new(Port(first) ?? 22, origin), resolver.Port(config));
            var isStated = first < OriginKind.Config;
            Assert.Equal(isStated ? User(first) : null, resolver.StatedUser);
            Assert.Equal(isStated ? Port(first) : null, resolver.StatedPort);
        }
    }

    [Fact]
    public void Without_a_saved_host_the_others_count()
    {
        var resolver = new HostResolver(null, null, null);

        Assert.Equal("me", resolver.User(new HostConfig("h") { User = "me" }, "local").Value);
        Assert.Equal(22, resolver.Port(new HostConfig("h")).Value);
    }
}
