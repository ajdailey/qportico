namespace QPortico.Core.Util.Os;

/// <summary>Whether somebody besides this account and the system's administrators controls a file.</summary>
public enum OtherWriters
{
    /// <summary>Nobody does.</summary>
    None,

    /// <summary>A right lets another account write it. A file system without rights lets everyone.</summary>
    Some,

    /// <summary>It belongs to another account, which can change its rights at any time.</summary>
    ForeignOwner,
}
