using QPortico.App.Config;
using QPortico.App.Hosts;
using QPortico.App.Tests.Connection;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Hosts;

/// <summary>The settings folder of a program, and any number of programs that use it.</summary>
internal sealed class HostsFixture : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    internal WritersTraits Os { get; } = new();

    internal TextLog Log { get; } = new();

    internal string Folder => _folder.Path;

    internal string HostsPath => _folder.File(HostStore.FileName);

    internal string RecentPath => _folder.File(RecentStore.FileName);

    /// <summary>The names of the files, without the lock.</summary>
    internal IEnumerable<string> Files =>
        Directory
            .GetFiles(_folder.Path)
            .Select(path => Path.GetFileName(path))
            .Where(name => name != SettingsStore.LockName);

    /// <summary>A program that has read the file.</summary>
    internal HostStore Started(TimeSpan? patience = null)
    {
        var store = new HostStore(_folder.Path, Os, Log, new SecretNames(), patience);
        store.Load();
        return store;
    }

    internal RecentStore Recent()
    {
        var store = new RecentStore(_folder.Path, OsTraits.Current, Log, new SecretNames());
        store.Load();
        return store;
    }

    /// <summary>Writes the file with these entries.</summary>
    internal void Write(string hosts, string groups = "", string more = "") =>
        File.WriteAllText(
            HostsPath,
            $$"""{"version":1{{more}},"groups":[{{groups}}],"hosts":[{{hosts}}]}"""
        );

    /// <summary>Writes the file and reads it.</summary>
    internal HostList Read(string hosts, string groups = "", string more = "")
    {
        Write(hosts, groups, more);
        var file = Started().Current;
        Assert.Equal(HostFileState.Usable, file.State);
        return file.List;
    }

    /// <summary>Holds the lock as another program does.</summary>
    internal FileStream HoldLock() =>
        OsTraits.Current.OpenOwnerOnly(
            _folder.File(SettingsStore.LockName),
            new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
            }
        );

    public void Dispose() => _folder.Dispose();
}
