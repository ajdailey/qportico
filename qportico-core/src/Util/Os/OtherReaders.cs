namespace QPortico.Core.Util.Os;

/// <summary>Whether accounts other than the owner can read a file.</summary>
public enum OtherReaders
{
    /// <summary>No right of the file lets them.</summary>
    None,

    /// <summary>
    /// A right does. The system and the administrators of Windows do not count: no right keeps them out.
    /// </summary>
    Some,

    /// <summary>
    /// The file system stores no rights, as FAT and some network drives do. The user cannot change
    /// them there.
    /// </summary>
    Unknown,
}
