using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using QPortico.Core.IO;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Tests.Util;

[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Every test that calls Windows is skipped elsewhere."
)]
public sealed class WindowsAccessTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(false, "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;S-1-5-21-1-2-3-1001)")]
    [InlineData(true, "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;S-1-5-21-1-2-3-1001)")]
    public void The_list_names_three_accounts_and_inherits_nothing(bool isFolder, string expected)
    {
        var list = WindowsAccess.OwnerOnly("S-1-5-21-1-2-3-1001", isFolder);

        Assert.Equal(expected, list);
        Assert.Equal(3, Regex.Count(list, @"\("));
    }

    [Fact]
    public void On_Windows_a_new_folder_and_its_new_parents_are_the_accounts_own()
    {
        SkipElsewhere();

        OsTraits.Current.CreateOwnerOnlyFolder(_folder.File("a", "b"));

        CheckOwn(new DirectoryInfo(_folder.File("a")).GetAccessControl());
        CheckOwn(new DirectoryInfo(_folder.File("a", "b")).GetAccessControl());
    }

    /// <summary>The user chose the folder, so only what is created in it is ours.</summary>
    [Fact]
    public void On_Windows_a_folder_that_exists_keeps_its_list()
    {
        SkipElsewhere();
        var shared = Shared();
        var before = Text(shared.GetAccessControl());

        AtomicFile.Write(Path.Combine(shared.FullName, "a.conf"), "one", OsTraits.Current);

        Assert.Equal(before, Text(shared.GetAccessControl()));
        CheckOwn(File(shared, "a.conf"));
    }

    /// <summary>The settings name hosts and commands, so a list that lets others read does not stay.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_Windows_a_replaced_file_is_the_accounts_own_and_stays_hidden(bool isHidden)
    {
        SkipElsewhere();
        var shared = Shared();
        var path = Path.Combine(shared.FullName, "a.conf");
        System.IO.File.WriteAllText(path, "old");
        if (isHidden)
        {
            System.IO.File.SetAttributes(path, FileAttributes.Hidden);
        }
        var readable = File(shared, "a.conf");
        readable.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                FileSystemRights.Read,
                AccessControlType.Allow
            )
        );
        new FileInfo(path).SetAccessControl(readable);
        Assert.Contains(";WD)", Text(File(shared, "a.conf")), StringComparison.Ordinal);

        AtomicFile.Write(path, "one", OsTraits.Current);
        AtomicFile.Write(path, "two", OsTraits.Current);

        Assert.Equal("two", System.IO.File.ReadAllText(path));
        CheckOwn(File(shared, "a.conf"));
        Assert.Equal(isHidden, System.IO.File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    /// <summary>The folder decides, also for a file that had a list of its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_Windows_a_document_has_the_list_of_any_new_file_there(bool replaces)
    {
        SkipElsewhere();
        var shared = Shared();
        System.IO.File.WriteAllText(Path.Combine(shared.FullName, "other"), "");
        var path = Path.Combine(shared.FullName, "a.png");
        if (replaces)
        {
            AtomicFile.Write(path, "old", OsTraits.Current);
        }

        AtomicFile.WriteWithFolderAccess(
            path,
            stream => stream.WriteByte(1),
            OsTraits.Current,
            TestContext.Current.CancellationToken
        );

        var list = File(shared, "a.png");
        Assert.False(list.AreAccessRulesProtected);
        Assert.Contains("BU", Text(list), StringComparison.Ordinal);
        Assert.Equal(Text(File(shared, "other")), Text(list));
    }

    [Fact]
    public void On_Windows_logs_stay_the_accounts_own_when_they_roll()
    {
        SkipElsewhere();
        var shared = Shared();
        var log = new LogFile(shared.FullName, OsTraits.Current, maxBytes: 20);
        log.Open();
        try
        {
            log.Write("the first line");
            log.Write("the second line");
        }
        finally
        {
            log.Close();
        }

        CheckOwn(File(shared, "qportico.log"));
        CheckOwn(File(shared, "qportico.log.1"));
    }

    [Fact]
    public void On_Windows_a_crash_file_is_the_accounts_own()
    {
        SkipElsewhere();
        var shared = Shared();

        var path = CrashLog.Write(shared.FullName, OsTraits.Current, "heading", "error");

        CheckOwn(new FileInfo(path!).GetAccessControl());
    }

    /// <summary>A known-hosts file, which the user or OpenSSH may have made.</summary>
    [Fact]
    public void On_Windows_an_existing_file_that_is_opened_keeps_its_list()
    {
        SkipElsewhere();
        var shared = Shared();
        var path = Path.Combine(shared.FullName, "known_hosts");
        System.IO.File.WriteAllText(path, "old");
        var before = Text(File(shared, "known_hosts"));

        using (
            var file = OsTraits.Current.OpenOwnerOnly(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.ReadWrite,
                }
            )
        )
        {
            Assert.Equal('o', file.ReadByte());
        }

        Assert.Equal(before, Text(File(shared, "known_hosts")));
    }

    [Fact]
    public void On_Windows_a_folder_that_is_open_to_others_is_closed()
    {
        SkipElsewhere();
        var shared = Shared();

        OsTraits.Current.MakeOwnerOnly(shared.FullName);

        var security = shared.GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        Assert.DoesNotContain(";BU)", Text(security), StringComparison.Ordinal);
    }

    [Fact]
    public void On_Windows_the_drive_of_the_system_stores_access_lists()
    {
        SkipElsewhere();

        Assert.True(OsTraits.Current.StoresAccess(_folder.File("missing", "folder")));
    }

    /// <summary>
    /// The answer is the same for a share that was asked in vain, so a pass alone does not show it. A trace of
    /// the names that the system looks up does.
    /// </summary>
    [Fact]
    public void On_Windows_a_share_is_not_asked()
    {
        SkipElsewhere();

        Assert.True(OsTraits.Current.StoresAccess(@"\\qportico-test.invalid\share\settings"));
    }

    [Theory]
    [InlineData("S-1-5-32-545", 0x1200A9, true, true)] // The users, "read and execute".
    [InlineData("S-1-1-0", 0x1, true, true)]
    [InlineData("S-1-1-0", unchecked((int)0x80000000), true, true)]
    [InlineData("S-1-1-0", 0x10000000, true, true)]
    [InlineData("S-1-5-21-1-2-3-1003", 0x1F01FF, true, true)]
    [InlineData("S-1-1-0", 0x1F01FF, false, false)]
    [InlineData("S-1-1-0", 0x100116, true, false)] // Write alone.
    [InlineData("S-1-5-18", 0x1F01FF, true, false)]
    [InlineData("S-1-5-32-544", 0x1F01FF, true, false)]
    [InlineData("S-1-3-4", 0x1F01FF, true, false)]
    [InlineData("S-1-5-21-1-2-3-1001", 0x1F01FF, true, false)]
    [InlineData("S-1-5-21-1-2-3-1002", 0x1F01FF, true, false)]
    public void An_entry_that_lets_another_account_read_counts(
        string who,
        int rights,
        bool allows,
        bool expected
    )
    {
        WindowsAccessEntry[] list = [new("S-1-5-18", 0x1F01FF, true), new(who, rights, allows)];

        Assert.Equal(expected, HasOthers(list));
        Assert.False(HasOthers([list[1] with { InheritOnly = true }]));

        static bool HasOthers(WindowsAccessEntry[] list) =>
            WindowsReaders.HasOthers(list, "S-1-5-21-1-2-3-1002", "S-1-5-21-1-2-3-1001");
    }

    [Fact]
    public void On_Windows_a_file_that_others_can_read_is_told_from_the_accounts_own()
    {
        SkipElsewhere();
        var os = OsTraits.Current;
        var open = Path.Combine(Shared().FullName, "a");
        System.IO.File.WriteAllText(open, "one");
        AtomicFile.Write(_folder.File("b"), "two", os);
        using var first = os.OpenExisting(open, FileAccess.Read, os.Reader);
        using var second = os.OpenExisting(_folder.File("b"), FileAccess.Read, os.Reader);

        Assert.Equal(OtherReaders.Some, os.ReadersOf(first, open));
        Assert.Equal(OtherReaders.None, os.ReadersOf(second, _folder.File("b")));
    }

    [Theory]
    [InlineData("S-1-1-0", 0x2, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x4, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x10000, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x40000, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x80000, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x40000000, OtherWriters.Some)]
    [InlineData("S-1-1-0", 0x10000000, OtherWriters.Some)]
    [InlineData("S-1-5-32-545", 0x1200A9, OtherWriters.None)] // The users, "read and execute".
    [InlineData("S-1-5-18", 0x1F01FF, OtherWriters.None)]
    [InlineData("S-1-5-32-544", 0x1F01FF, OtherWriters.None)]
    [InlineData("S-1-5-21-1-2-3-1001", 0x1F01FF, OtherWriters.None)]
    public void An_entry_that_lets_another_account_write_counts(
        string who,
        int rights,
        OtherWriters expected
    )
    {
        const string account = "S-1-5-21-1-2-3-1001";
        var entry = new WindowsAccessEntry(who, rights, Allows: true);

        Assert.Equal(expected, WindowsReaders.Writers([entry], account, account));
        Assert.Equal(expected, WindowsReaders.Writers([entry], "S-1-5-18", account));
        Assert.Equal(expected, WindowsReaders.Writers([entry], "S-1-5-32-544", account));
        Assert.Equal(
            OtherWriters.None,
            WindowsReaders.Writers([entry with { Allows = false }], account, account)
        );
        foreach (var owner in new[] { "S-1-5-21-1-2-3-1002", null })
        {
            Assert.Equal(
                OtherWriters.ForeignOwner,
                WindowsReaders.Writers([entry], owner, account)
            );
        }
    }

    [Fact]
    public void On_Windows_a_file_that_others_can_write_is_told_from_the_accounts_own()
    {
        SkipElsewhere();
        var os = OsTraits.Current;
        var path = _folder.File("a");
        AtomicFile.Write(path, "one", os);
        using (var own = os.OpenExisting(path, FileAccess.Read, os.Reader))
        {
            Assert.Equal(OtherWriters.None, os.WritersOf(own));
        }
        var security = new FileInfo(path).GetAccessControl();
        security.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Modify,
                AccessControlType.Allow
            )
        );
        new FileInfo(path).SetAccessControl(security);
        using var open = os.OpenExisting(path, FileAccess.Read, os.Reader);

        Assert.Equal(OtherWriters.Some, os.WritersOf(open));
    }

    [Fact]
    public async Task On_Windows_a_pipe_is_refused()
    {
        SkipElsewhere();
        var name = "qportico-test-" + Guid.NewGuid().ToString("N");
        await using var server = new System.IO.Pipes.NamedPipeServerStream(name);

        Assert.Throws<NotAFileException>(() =>
            OsTraits
                .Current.OpenExisting(@"\\.\pipe\" + name, FileAccess.Read, FileShare.ReadWrite)
                .Dispose()
        );
    }

    private static void SkipElsewhere() =>
        Assert.SkipUnless(Path.DirectorySeparatorChar == '\\', "Only Windows has access lists");

    /// <summary>A folder whose files every account can read, as outside the user's profile.</summary>
    private DirectoryInfo Shared()
    {
        var folder = Directory.CreateDirectory(_folder.File("shared"));
        var security = folder.GetAccessControl();
        security.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read,
                InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        folder.SetAccessControl(security);
        return folder;
    }

    private static FileSecurity File(DirectoryInfo folder, string name) =>
        new FileInfo(Path.Combine(folder.FullName, name)).GetAccessControl();

    private static string Text(FileSystemSecurity security) =>
        security.GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    private static void CheckOwn(FileSystemSecurity security)
    {
        using var identity = WindowsIdentity.GetCurrent();
        Assert.True(security.AreAccessRulesProtected, "It inherits.");
        Assert.Equal(
            new[] { "S-1-5-18", "S-1-5-32-544", identity.User!.Value }.Order(),
            security
                .GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(rule =>
                {
                    Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
                    Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
                    return rule.IdentityReference.Value;
                })
                .Order()
        );
    }
}
