using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Connection;

/// <summary>How to reach a host, and what to do there.</summary>
/// <param name="Target">The host, the route to it and the login.</param>
public sealed record HostPlan(SshTarget Target)
{
    /// <summary>The tunnels to open after the login.</summary>
    public IReadOnlyList<ConfigValue<ConfigForward>> Tunnels { get; init; } = [];

    /// <summary>
    /// The lines of the configuration without an effect that the user has to know of, each once, for all hosts of the
    /// route.
    /// </summary>
    public IReadOnlyList<ConfigNote> Notes { get; init; } = [];

    /// <summary>How many more such lines there are. They were only counted, and can matter to the user.</summary>
    public int MoreNotes { get; init; }

    /// <summary>
    /// Set when a line without an effect could have changed the route: connect only after the user has agreed.
    /// </summary>
    public RouteDoubt? Doubt { get; init; }

    /// <summary>Returns the destination.</summary>
    public override string ToString() => Target.ToString();
}
