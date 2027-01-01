using QPortico.App.Hosts;

namespace QPortico.App.Connection;

/// <summary>A saved host as the list has it, for a connection.</summary>
/// <param name="Host">The host.</param>
/// <param name="Group">Its group; null without one.</param>
/// <param name="Flaws">What keeps it from connecting.</param>
public sealed record SavedTarget(SavedHost Host, HostGroup? Group, HostFlaws Flaws)
{
    /// <summary>Returns a host of a list; null when the list has none with the id.</summary>
    public static SavedTarget? Find(HostList list, string id) =>
        list.Find(id) is { } host
            ? new SavedTarget(host, list.FindGroup(host.GroupId), list.FlawsOf(host))
            : null;

    /// <summary>Whether a connection to the two differs. A name or a favorite changes nothing.</summary>
    internal bool IsSameTarget(SavedTarget other) =>
        Host.Address == other.Host.Address
        && Host.Settings == other.Host.Settings
        && Group?.Settings == other.Group?.Settings
        && Flaws == other.Flaws;
}

/// <summary>Where a session connects to.</summary>
/// <param name="Typed">What the user typed. For a saved host it has the address, and a user or port only when typed.</param>
/// <param name="Saved">The saved host; null for none.</param>
internal sealed record HostRequest(Destination Typed, SavedTarget? Saved = null)
{
    /// <summary>Asks for a host that is not saved.</summary>
    public static implicit operator HostRequest(Destination typed) => new(typed);

    /// <summary>Asks for a saved host as it is.</summary>
    public static HostRequest Of(SavedTarget saved) =>
        new(new Destination(saved.Host.Address, null), saved);

    /// <summary>Returns the request with the host as the list has it now. One that was deleted stays as it was.</summary>
    /// <param name="find">Finds a host by its id.</param>
    internal HostRequest Refresh(Func<string, SavedTarget?> find) =>
        Saved is { } saved && find(saved.Host.Id) is { } now
            ? new HostRequest(Typed with { Host = now.Host.Address }, now)
            : this;

    /// <summary>The destination as far as it is stated before the configuration file.</summary>
    internal Destination Stated
    {
        get
        {
            var resolver = Resolver;
            return new Destination(Typed.Host, resolver.StatedUser, resolver.StatedPort);
        }
    }

    /// <summary>Decides between the sources of this request.</summary>
    internal HostResolver Resolver => new(Typed, Saved?.Host.Settings, Saved?.Group);
}
