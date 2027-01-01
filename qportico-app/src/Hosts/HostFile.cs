using QPortico.Core.Util.Os;

namespace QPortico.App.Hosts;

/// <summary>Whether <c>hosts.json</c> can be used.</summary>
public enum HostFileState
{
    /// <summary>It can, or there is none yet.</summary>
    Usable,

    /// <summary>It is damaged or cannot be read. Nothing is saved over it.</summary>
    Damaged,

    /// <summary>A newer version wrote it. Nothing is changed in it.</summary>
    Newer,
}

/// <summary>What the last reading of <c>hosts.json</c> gave.</summary>
/// <param name="List">The hosts; empty unless the file can be used.</param>
/// <param name="State">Whether it can be used.</param>
/// <param name="Path">The file.</param>
public sealed record HostFile(HostList List, HostFileState State, string Path)
{
    /// <summary>Who else could have written it; null when the system does not say, see <see cref="Doubt"/>.</summary>
    public OtherWriters? Writers { get; init; } = OtherWriters.None;

    /// <summary>Why the system does not say, or null.</summary>
    public string? Doubt { get; init; }

    /// <summary>
    /// The number of the last reading that another account could have changed; 0 once the user has checked the hosts, see
    /// <see cref="HostStore.Check"/>. It stays when the file becomes safe: an address can have been changed before that.
    /// </summary>
    public int Finding { get; init; }
}

/// <summary>How a change of the list ended.</summary>
public enum HostSave
{
    /// <summary>It is saved.</summary>
    Saved,

    /// <summary>The file could not be written, or another program held it too long.</summary>
    Failed,

    /// <summary>The file cannot be used, see <see cref="HostFile.State"/>.</summary>
    Unusable,

    /// <summary>The list or the file would be over its limit.</summary>
    Full,

    /// <summary>Another host or group got the name meanwhile.</summary>
    NameTaken,

    /// <summary>Another program changed the host or group meanwhile.</summary>
    Changed,

    /// <summary>The group was deleted meanwhile.</summary>
    GroupGone,
}

/// <summary>What a change makes of the list.</summary>
/// <param name="List">The new list; null to leave the file as it is.</param>
/// <param name="Result">How it ended, when there is no new list.</param>
public readonly record struct HostChange(HostList? List, HostSave Result = HostSave.Saved)
{
    /// <summary>Saves a list.</summary>
    public static implicit operator HostChange(HostList list) => new(list);

    /// <summary>Saves nothing.</summary>
    public static implicit operator HostChange(HostSave result) => new(null, result);
}
