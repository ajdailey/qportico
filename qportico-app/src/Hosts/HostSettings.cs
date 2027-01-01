namespace QPortico.App.Hosts;

/// <summary>The settings that a host or a group can state. Null leaves one to the next source.</summary>
/// <param name="User">The user name on the host. It never has a colon, as in <c>name:password</c>.</param>
/// <param name="Port">The port.</param>
public sealed record HostSettings(string? User = null, int? Port = null)
{
    /// <summary>The keys of a newer version.</summary>
    internal KeptKeys Kept { get; init; }

    /// <summary>Returns these settings, with those of a group for what they do not state.</summary>
    /// <param name="group">The settings of the group.</param>
    public HostSettings Over(HostSettings group) =>
        new(User ?? group.User, Port ?? group.Port) { Kept = Kept.Over(group.Kept) };

    /// <summary>Returns no value: a user name can hold a password.</summary>
    public override string ToString() => nameof(HostSettings);
}
