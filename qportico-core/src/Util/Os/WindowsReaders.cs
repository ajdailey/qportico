namespace QPortico.Core.Util.Os;

/// <summary>One entry of a Windows access list.</summary>
/// <param name="Who">The security identifier it is for.</param>
/// <param name="Rights">The access mask.</param>
/// <param name="Allows">False for an entry that denies.</param>
/// <param name="InheritOnly">Whether it counts only for what is inside a folder.</param>
internal readonly record struct WindowsAccessEntry(
    string Who,
    int Rights,
    bool Allows,
    bool InheritOnly = false
);

/// <summary>Decides from an access list who can read or write a file. It calls nothing of Windows.</summary>
internal static class WindowsReaders
{
    private const string _system = "S-1-5-18";
    private const string _administrators = "S-1-5-32-544";

    /// <summary>Stands for the owner.</summary>
    private const string _ownerRights = "S-1-3-4";

    /// <summary>FILE_READ_DATA, GENERIC_READ and GENERIC_ALL.</summary>
    private const int _reads = 0x1 | unchecked((int)0x80000000) | 0x10000000;

    /// <summary>
    /// FILE_WRITE_DATA, FILE_APPEND_DATA, DELETE, WRITE_DAC, WRITE_OWNER, GENERIC_WRITE and GENERIC_ALL: each
    /// lets an account change the content, at once or after another step.
    /// </summary>
    private const int _writes = 0x2 | 0x4 | 0x10000 | 0x40000 | 0x80000 | 0x40000000 | 0x10000000;

    /// <summary>
    /// Whether an entry lets another one read. Entries that deny are not weighed against it: a warning
    /// too many is better than one too few.
    /// </summary>
    /// <param name="entries">The list.</param>
    /// <param name="owner">The file's owner.</param>
    /// <param name="account">The account the program runs as.</param>
    internal static bool HasOthers(
        IEnumerable<WindowsAccessEntry> entries,
        string? owner,
        string account
    ) => LetsOthers(entries, _reads, owner, account);

    /// <summary>
    /// Who controls the content of a file. The owner has to be this account, the system or the
    /// administrators. Entries that deny are not weighed, as above.
    /// </summary>
    /// <param name="entries">The list.</param>
    /// <param name="owner">The file's owner.</param>
    /// <param name="account">The account the program runs as.</param>
    internal static OtherWriters Writers(
        IEnumerable<WindowsAccessEntry> entries,
        string? owner,
        string account
    ) =>
        owner is not (_system or _administrators) && owner != account ? OtherWriters.ForeignOwner
        : LetsOthers(entries, _writes, owner, account) ? OtherWriters.Some
        : OtherWriters.None;

    private static bool LetsOthers(
        IEnumerable<WindowsAccessEntry> entries,
        int rights,
        string? owner,
        string account
    ) =>
        entries.Any(entry =>
            entry is { Allows: true, InheritOnly: false }
            && (entry.Rights & rights) != 0
            && entry.Who is not (_system or _administrators or _ownerRights)
            && entry.Who != owner
            && entry.Who != account
        );
}
